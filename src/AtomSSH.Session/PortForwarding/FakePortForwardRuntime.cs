using System.Collections.Concurrent;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Session.PortForwarding;

public sealed class FakePortForwardRuntime : IPortForwardRuntime
{
    private readonly ConcurrentDictionary<PortForwardInstanceId, PortForwardProfile> _instances = new();

    public Task<OperationResult<PortForwardInstanceId>> StartAsync(
        PortForwardProfile profile,
        ConnectionRoute route,
        CancellationToken cancellationToken, PortForwardInstanceId? requestedId = null)
    {
        return Register(profile, requestedId, cancellationToken);
    }

    public Task<OperationResult<PortForwardInstanceId>> StartOnSessionAsync(PortForwardProfile profile, SshSessionInstanceId session,
        CancellationToken token, PortForwardInstanceId? requestedId = null) => Register(profile, requestedId, token);

    private Task<OperationResult<PortForwardInstanceId>> Register(PortForwardProfile profile, PortForwardInstanceId? requestedId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var id = requestedId ?? PortForwardInstanceId.New();
        return Task.FromResult(_instances.TryAdd(id, profile) ? OperationResult<PortForwardInstanceId>.Success(id)
            : OperationResult<PortForwardInstanceId>.Failure(new(SshErrorKind.Internal, "Forwarding instance could not be registered.")));
    }

    public Task<OperationResult> StopAsync(PortForwardInstanceId instanceId, CancellationToken cancellationToken)
    {
        _instances.TryRemove(instanceId, out _);
        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult<IReadOnlyList<PortForwardStatus>>> ListAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<PortForwardStatus> statuses = _instances
            .Select(pair => new PortForwardStatus(pair.Key, pair.Value.Id, pair.Value.ProfileId, PortForwardState.Running))
            .ToArray();
        return Task.FromResult(OperationResult<IReadOnlyList<PortForwardStatus>>.Success(statuses));
    }
}
