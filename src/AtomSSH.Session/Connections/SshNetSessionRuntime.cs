using System.Collections.Concurrent;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Session.Errors;
using AtomSSH.Session.HostKeys;
using AtomSSH.Session.Terminal;
using Renci.SshNet;

namespace AtomSSH.Session.Connections;

internal sealed class SshNetSessionRuntime : ISshSessionRuntime, ISshSessionFactory
{
    private readonly SshNetClientConnector _connector;
    private readonly IConnectionHistory? _history;
    private readonly ChannelSettingsReader _channelSettings;
    private readonly ConcurrentDictionary<SshSessionInstanceId, SshNetSessionState> _sessions = new();

    public SshNetSessionRuntime(SshNetClientConnector connector, IConnectionHistory? history = null,
        IApplicationSettingsRepository? settings = null, ISshProfileRepository? profiles = null)
    {
        _connector = connector;
        _history = history;
        _channelSettings = new(settings, profiles);
    }

    public Task<OperationResult<SshSessionInstanceId>> OpenAsync(
        SshProfile profile,
        ConnectionRoute route,
        CancellationToken cancellationToken)
    {
        return OpenTerminalAsync(profile, route, cancellationToken);
    }

    public async Task<OperationResult<SshSessionInstanceId>> OpenTerminalAsync(
        SshProfile profile,
        ConnectionRoute route,
        CancellationToken cancellationToken, SshSessionInstanceId? requestedId = null)
    {
        if (profile.CredentialRef is null)
        {
            return OperationResult<SshSessionInstanceId>.Failure(new SshError(
                SshErrorKind.Validation,
                "SSH profile does not reference a credential."));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var connectionResult = await _connector.ConnectSshClientAsync(profile, route, cancellationToken)
                .ConfigureAwait(false);
            if (!connectionResult.Succeeded || connectionResult.Value is null)
            {
                return OperationResult<SshSessionInstanceId>.Failure(connectionResult.Error!);
            }

            var sessionId = requestedId ?? SshSessionInstanceId.New();
            var size = profile.TerminalProfile?.InitialSize ?? new TerminalSize(80, 24);
            var connection = connectionResult.Value;
            try
            {
                var settings = await _channelSettings.ReadAsync(profile.TerminalProfile, cancellationToken, profile.Id).ConfigureAwait(false);
                if (!settings.Succeeded)
                {
                    connection.Dispose();
                    return OperationResult<SshSessionInstanceId>.Failure(settings.Error!);
                }
                var terminalChannel = CreateChannel(sessionId, connection.Client, size, settings.Value!);
                var state = new SshNetSessionState(profile, route, connection, terminalChannel);

                if (!_sessions.TryAdd(sessionId, state))
                {
                    state.Dispose();
                    return OperationResult<SshSessionInstanceId>.Failure(new SshError(
                        SshErrorKind.Internal,
                        "SSH session could not be registered."));
                }

                return OperationResult<SshSessionInstanceId>.Success(sessionId);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        catch (HostKeyRejectedException exception)
        {
            return OperationResult<SshSessionInstanceId>.Failure(exception.Error);
        }
        catch (Exception exception)
        {
            return OperationResult<SshSessionInstanceId>.Failure(SshNetErrorMapper.Map(exception));
        }
    }

    public Task<OperationResult<ITerminalChannel>> GetTerminalChannelAsync(
        SshSessionInstanceId sessionId,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(_sessions.TryGetValue(sessionId, out var state) && state.FirstChannel is { } channel
            ? OperationResult<ITerminalChannel>.Success(channel)
            : OperationResult<ITerminalChannel>.Failure(new SshError(
                SshErrorKind.Validation,
                "SSH session was not found.",
                sessionId.Value.ToString())));
    }

    private static SshNetTerminalChannel CreateChannel(SshSessionInstanceId id, SshClient client, TerminalSize size, TerminalChannelSettings settings)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size.Columns, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(size.Rows, 1);
        var shell = client.CreateShellStream("xterm-256color", (uint)size.Columns, (uint)size.Rows, 0, 0, 4096);
        return new SshNetTerminalChannel(id, shell, settings);
    }

    public async Task<OperationResult<ITerminalChannel>> OpenTerminalChannelAsync(SshSessionInstanceId id,
        TerminalSize size, CancellationToken token)
    {
        if (!_sessions.TryGetValue(id, out var state))
            return OperationResult<ITerminalChannel>.Failure(new SshError(SshErrorKind.Validation, "SSH session was not found."));
        try
        {
            var settings = await _channelSettings.ReadAsync(state.OriginalOverrides, token, state.ProfileId).ConfigureAwait(false);
            if (!settings.Succeeded) return OperationResult<ITerminalChannel>.Failure(settings.Error!);
            var channel = await Task.Run(() => CreateChannel(id, state.Connection.Client, size, settings.Value!), token).ConfigureAwait(false);
            if (!token.IsCancellationRequested && state.AddChannel(channel))
                return OperationResult<ITerminalChannel>.Success(channel);
            channel.Dispose();
            token.ThrowIfCancellationRequested();
            return OperationResult<ITerminalChannel>.Failure(new SshError(SshErrorKind.Network, "SSH session has closed."));
        }
        catch (Exception ex) { return OperationResult<ITerminalChannel>.Failure(SshNetErrorMapper.Map(ex)); }
    }

    public async Task<OperationResult> CloseTerminalChannelAsync(SshSessionInstanceId id, TerminalChannelId channelId, CancellationToken token)
    {
        if (!_sessions.TryGetValue(id, out var state)) return OperationResult.Success();
        var channel = state.RemoveChannel(channelId, out var last);
        try { channel?.Dispose(); }
        catch (Exception ex)
        {
            if (last) await CloseStateAsync(id, state).ConfigureAwait(false);
            return OperationResult.Failure(SshNetErrorMapper.Map(ex));
        }
        return last ? await CloseStateAsync(id, state).ConfigureAwait(false) : OperationResult.Success();
    }

    public Task<OperationResult<SshSessionSnapshot>> GetSnapshotAsync(
        SshSessionInstanceId sessionId,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(_sessions.TryGetValue(sessionId, out var state)
            ? OperationResult<SshSessionSnapshot>.Success(state.ToSnapshot(sessionId))
            : OperationResult<SshSessionSnapshot>.Failure(new SshError(
                SshErrorKind.Validation,
                "SSH session was not found.",
                sessionId.Value.ToString())));
    }

    public Task<OperationResult<IReadOnlyList<SshSessionSnapshot>>> ListSnapshotsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<SshSessionSnapshot> snapshots = _sessions
            .Select(pair => pair.Value.ToSnapshot(pair.Key))
            .ToArray();
        return Task.FromResult(OperationResult<IReadOnlyList<SshSessionSnapshot>>.Success(snapshots));
    }

    public Task<OperationResult> CloseAsync(SshSessionInstanceId sessionId, CancellationToken cancellationToken) =>
        _sessions.TryGetValue(sessionId, out var state) ? CloseStateAsync(sessionId, state) : Task.FromResult(OperationResult.Success());

    private async Task<OperationResult> CloseStateAsync(SshSessionInstanceId sessionId, SshNetSessionState state)
    {
        try
        {
            await ReleaseStateAsync(sessionId, state).ConfigureAwait(false);
            return OperationResult.Success();
        }
        catch (Exception exception) { return OperationResult.Failure(SshNetErrorMapper.Map(exception)); }
    }

    private async Task ReleaseStateAsync(SshSessionInstanceId sessionId, SshNetSessionState state)
    {
        try { await state.CloseAsync().ConfigureAwait(false); }
        finally { _sessions.TryRemove(new KeyValuePair<SshSessionInstanceId, SshNetSessionState>(sessionId, state)); }
    }

    internal IDisposable? AcquireConnection(SshSessionInstanceId id, SshProfileId profile, out SshClient? client)
    {
        client = null;
        if (!_sessions.TryGetValue(id, out var state) || !state.Acquire(profile)) return null;
        client = state.Connection.Client;
        return new ConnectionLease(() =>
        {
            if (!state.Release()) return;
            try { ReleaseStateAsync(id, state).GetAwaiter().GetResult(); }
            finally { _history?.EndAsync(profile.Value, id.Value).GetAwaiter().GetResult(); }
        });
    }

    private sealed class ConnectionLease(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    private sealed class SshNetSessionState : IDisposable
    {
        private readonly object _gate = new();
        private readonly Dictionary<TerminalChannelId, SshNetTerminalChannel> _channels = [];
        private bool _disposed;
        private Task? _closing;
        private int _leases;
        private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;
        public bool Acquire(SshProfileId profile)
        {
            lock (_gate)
            {
                if (_closing is not null || _disposed || ProfileId != profile || !Connection.Client.IsConnected || _channels.Count + _leases == 0)
                    return false;
                _leases++;
                return true;
            }
        }
        public bool Release()
        {
            lock (_gate) return --_leases == 0 && _channels.Count == 0;
        }
        public SshNetSessionState(
            SshProfile profile,
            ConnectionRoute route,
            SshNetClientConnection<SshClient> connection,
            SshNetTerminalChannel terminalChannel)
        {
            ProfileId = profile.Id;
            OriginalOverrides = profile.TerminalProfile;
            Route = route;
            Connection = connection;
            _channels.Add(terminalChannel.Id, terminalChannel);
        }

        public SshProfileId ProfileId { get; }
        public TerminalProfile? OriginalOverrides { get; }
        private ConnectionRoute Route { get; }

        public SshNetClientConnection<SshClient> Connection { get; }

        public SshNetTerminalChannel? FirstChannel { get { lock (_gate) return _channels.Values.FirstOrDefault(); } }

        public bool AddChannel(SshNetTerminalChannel channel)
        {
            lock (_gate)
            {
                if (_channels.Count == 0 || _disposed || _closing is not null) return false;
                _channels.Add(channel.Id, channel);
                return true;
            }
        }

        public SshNetTerminalChannel? RemoveChannel(TerminalChannelId id, out bool last)
        {
            lock (_gate)
            {
                _channels.Remove(id, out var channel);
                last = _channels.Count == 0 && _leases == 0;
                return channel;
            }
        }

        public SshSessionSnapshot ToSnapshot(SshSessionInstanceId sessionId)
        {
            lock (_gate)
            {
                if (_closing is not null || _disposed)
                    return new(sessionId, ProfileId, SshSessionState.Disconnecting, Route: Route, StartedAt: _started);
                var state = Connection.Client.IsConnected ? SshSessionState.Connected : SshSessionState.Disconnected;
                return new(sessionId, ProfileId, state, Route: Route, StartedAt: _started,
                    ServerFingerprint: Connection.Fingerprint, Encryption: Connection.Client.ConnectionInfo.CurrentServerEncryption,
                    KeyExchange: Connection.Client.ConnectionInfo.CurrentKeyExchangeAlgorithm);
            }
        }

        public Task CloseAsync()
        {
            lock (_gate) return _closing ??= Task.Run(Dispose);
        }

        public void Dispose()
        {
            SshNetTerminalChannel[] channels;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                channels = _channels.Values.ToArray();
                _channels.Clear();
            }
            List<Exception>? errors = null;
            foreach (var channel in channels)
            {
                try { channel.Dispose(); }
                catch (Exception ex) { (errors ??= []).Add(ex); }
            }
            try { Connection.Dispose(); }
            catch (Exception ex) { (errors ??= []).Add(ex); }
            if (errors is not null) throw new AggregateException(errors);
        }
    }
}
