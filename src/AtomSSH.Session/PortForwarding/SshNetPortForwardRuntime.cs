using System.Collections.Concurrent;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Session.Connections;
using AtomSSH.Session.Errors;
using Renci.SshNet;

namespace AtomSSH.Session.PortForwarding;

internal sealed class SshNetPortForwardRuntime : IPortForwardRuntime, IDisposable
{
    private readonly SshNetSessionRuntime? _sessions;
    private readonly ISshProfileRepository _profiles;
    private readonly SshNetClientConnector _connector;
    private readonly ConcurrentDictionary<PortForwardInstanceId, RuntimePortForwardInstance> _instances = new();

    public SshNetPortForwardRuntime(
        ISshProfileRepository profiles,
        SshNetClientConnector connector, SshNetSessionRuntime? sessions = null)
    {
        _profiles = profiles;
        _connector = connector;
        _sessions = sessions;
    }

    public async Task<OperationResult<PortForwardInstanceId>> StartAsync(
        PortForwardProfile profile,
        ConnectionRoute route,
        CancellationToken cancellationToken, PortForwardInstanceId? requestedId = null)
    {
        var sshProfileResult = await _profiles.GetAsync(profile.ProfileId, cancellationToken).ConfigureAwait(false);
        if (!sshProfileResult.Succeeded || sshProfileResult.Value is null)
        {
            return OperationResult<PortForwardInstanceId>.Failure(sshProfileResult.Error ?? new SshError(
                SshErrorKind.Validation,
                "SSH profile was not found.",
                profile.ProfileId.Value.ToString()));
        }

        var connectionResult = await _connector.ConnectSshClientAsync(sshProfileResult.Value, route, cancellationToken)
            .ConfigureAwait(false);
        if (!connectionResult.Succeeded || connectionResult.Value is null)
        {
            return OperationResult<PortForwardInstanceId>.Failure(connectionResult.Error!);
        }

        var connection = connectionResult.Value;
        return StartListener(profile, connection.Client, connection, null, requestedId ?? PortForwardInstanceId.New(), cancellationToken);
    }

    public Task<OperationResult<PortForwardInstanceId>> StartOnSessionAsync(
        PortForwardProfile profile, SshSessionInstanceId session, CancellationToken token, PortForwardInstanceId? requestedId = null)
    {
        return Task.Run(() =>
        {
            SshClient? client = null;
            var lease = _sessions?.AcquireConnection(session, profile.ProfileId, out client);
            if (lease is null || client is null)
                return OperationResult<PortForwardInstanceId>.Failure(new SshError(SshErrorKind.Validation, "Connect to the host first."));
            return StartListener(profile, client, lease, session, requestedId ?? PortForwardInstanceId.New(), token);
        }, token);
    }

    private OperationResult<PortForwardInstanceId> StartListener(PortForwardProfile profile,
        SshClient client, IDisposable owner, SshSessionInstanceId? session, PortForwardInstanceId id, CancellationToken token)
    {
        ForwardedPort? port = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var created = CreateForwardedPort(profile);
            if (!created.Succeeded) return OperationResult<PortForwardInstanceId>.Failure(created.Error!);
            port = created.Value!;
            client.AddForwardedPort(port);
            port.Start();
            token.ThrowIfCancellationRequested();
            if (!_instances.TryAdd(id, new(profile, client, owner, port, session)))
                return OperationResult<PortForwardInstanceId>.Failure(new(SshErrorKind.Internal, "Forwarding instance could not be registered."));
            port = null;
            owner = null!;
            return OperationResult<PortForwardInstanceId>.Success(id);
        }
        catch (Exception ex) { return OperationResult<PortForwardInstanceId>.Failure(SshNetErrorMapper.Map(ex)); }
        finally
        {
            try { if (port is not null) ReleasePort(client, port); }
            finally { owner?.Dispose(); }
        }
    }

    private static void ReleasePort(SshClient client, ForwardedPort port)
    {
        try { if (client.IsConnected && client.ForwardedPorts.Contains(port)) client.RemoveForwardedPort(port); }
        finally { port.Dispose(); }
    }

    public void Dispose()
    {
        foreach (var id in _instances.Keys) StopAsync(id, CancellationToken.None).GetAwaiter().GetResult();
    }

    public async Task<OperationResult> StopAsync(PortForwardInstanceId instanceId, CancellationToken cancellationToken)
    {
        if (!_instances.TryGetValue(instanceId, out var state)) return OperationResult.Success();
        var result = await state.StopAsync().ConfigureAwait(false);
        _instances.TryRemove(new KeyValuePair<PortForwardInstanceId, RuntimePortForwardInstance>(instanceId, state));
        return result;
    }

    public Task<OperationResult<IReadOnlyList<PortForwardStatus>>> ListAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<PortForwardStatus> statuses = _instances
            .Select(pair => pair.Value.ToStatus(pair.Key))
            .ToArray();
        return Task.FromResult(OperationResult<IReadOnlyList<PortForwardStatus>>.Success(statuses));
    }

    private static OperationResult<ForwardedPort> CreateForwardedPort(PortForwardProfile profile)
    {
        try
        {
            return profile.Kind switch
            {
                PortForwardKind.Local => CreateLocalForward(profile),
                PortForwardKind.Remote => CreateRemoteForward(profile),
                PortForwardKind.DynamicSocks => OperationResult<ForwardedPort>.Success(
                    new ForwardedPortDynamic(profile.Local.Host, (uint)profile.Local.Port)),
                _ => OperationResult<ForwardedPort>.Failure(new SshError(
                    SshErrorKind.Validation,
                    "Unsupported port forward kind."))
            };
        }
        catch (Exception exception)
        {
            return OperationResult<ForwardedPort>.Failure(SshNetErrorMapper.Map(exception));
        }
    }

    private static OperationResult<ForwardedPort> CreateLocalForward(PortForwardProfile profile)
    {
        if (profile.Remote is null)
        {
            return OperationResult<ForwardedPort>.Failure(new SshError(
                SshErrorKind.Validation,
                "Local port forwarding requires a remote endpoint."));
        }

        return OperationResult<ForwardedPort>.Success(new ForwardedPortLocal(
            profile.Local.Host,
            (uint)profile.Local.Port,
            profile.Remote.Host,
            (uint)profile.Remote.Port));
    }

    private static OperationResult<ForwardedPort> CreateRemoteForward(PortForwardProfile profile)
    {
        if (profile.Remote is null)
        {
            return OperationResult<ForwardedPort>.Failure(new SshError(
                SshErrorKind.Validation,
                "Remote port forwarding requires a remote bind endpoint."));
        }

        return OperationResult<ForwardedPort>.Success(new ForwardedPortRemote(
            profile.Remote.Host,
            (uint)profile.Remote.Port,
            profile.Local.Host,
            (uint)profile.Local.Port));
    }

    private sealed class RuntimePortForwardInstance(PortForwardProfile rule, SshClient client,
        IDisposable owner, ForwardedPort port, SshSessionInstanceId? session)
    {
        private readonly object _gate = new();
        private Task<OperationResult>? _stopping;

        public PortForwardStatus ToStatus(PortForwardInstanceId id)
        {
            lock (_gate)
            {
                var state = _stopping is not null ? PortForwardState.Stopping :
                    port.IsStarted && client.IsConnected ? PortForwardState.Running : PortForwardState.Stopped;
                return new(id, rule.Id, rule.ProfileId, state, SessionId: session, ActiveProfile: rule);
            }
        }

        public Task<OperationResult> StopAsync()
        {
            lock (_gate)
                return _stopping ??= Task.Run(() =>
                {
                    try
                    {
                        try { ReleasePort(client, port); }
                        finally { owner.Dispose(); }
                        return OperationResult.Success();
                    }
                    catch (Exception ex) { return OperationResult.Failure(SshNetErrorMapper.Map(ex)); }
                });
        }
    }
}
