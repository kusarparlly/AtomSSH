using System.Collections.Concurrent;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Session.Connections;

public sealed class FakeSshSessionRuntime(IApplicationSettingsRepository? settings = null, ISshProfileRepository? profiles = null) : ISshSessionRuntime, ISshSessionFactory
{
    private readonly Terminal.ChannelSettingsReader _channelSettings = new(settings, profiles);
    private readonly ConcurrentDictionary<SshSessionInstanceId, FakeSessionState> _sessions = new();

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
        var sessionId = requestedId ?? SshSessionInstanceId.New();
        var options = await _channelSettings.ReadAsync(profile.TerminalProfile, cancellationToken).ConfigureAwait(false);
        if (!options.Succeeded) return OperationResult<SshSessionInstanceId>.Failure(options.Error!);
        var state = new FakeSessionState(profile.Id, route, profile.TerminalProfile);
        var primary = new FakeTerminalChannel(sessionId, options.Value);
        state.Channels.Add(primary.Id, primary);
        if (!_sessions.TryAdd(sessionId, state))
            return OperationResult<SshSessionInstanceId>.Failure(new(SshErrorKind.Internal, "SSH session could not be registered."));
        return OperationResult<SshSessionInstanceId>.Success(sessionId);
    }

    public Task<OperationResult<ITerminalChannel>> GetTerminalChannelAsync(
        SshSessionInstanceId sessionId,
        CancellationToken cancellationToken)
    {
        FakeTerminalChannel? primary = null;
        if (_sessions.TryGetValue(sessionId, out var state))
            lock (state) primary = state.Channels.Values.FirstOrDefault();
        return Task.FromResult(primary is not null
            ? OperationResult<ITerminalChannel>.Success(primary)
            : OperationResult<ITerminalChannel>.Failure(new SshError(
                SshErrorKind.Validation,
                "SSH session was not found.",
                sessionId.Value.ToString())));
    }

    public Task<OperationResult<SshSessionSnapshot>> GetSnapshotAsync(
        SshSessionInstanceId sessionId,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(_sessions.TryGetValue(sessionId, out var state)
            ? OperationResult<SshSessionSnapshot>.Success(new SshSessionSnapshot(
                sessionId,
                state.ProfileId,
                SshSessionState.Connected, Route: state.Route))
            : OperationResult<SshSessionSnapshot>.Failure(new SshError(
                SshErrorKind.Validation,
                "SSH session was not found.",
                sessionId.Value.ToString())));
    }

    public Task<OperationResult<IReadOnlyList<SshSessionSnapshot>>> ListSnapshotsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<SshSessionSnapshot> snapshots = _sessions
            .Select(pair => new SshSessionSnapshot(pair.Key, pair.Value.ProfileId, SshSessionState.Connected, Route: pair.Value.Route))
            .ToArray();
        return Task.FromResult(OperationResult<IReadOnlyList<SshSessionSnapshot>>.Success(snapshots));
    }

    public Task<OperationResult> CloseAsync(SshSessionInstanceId sessionId, CancellationToken cancellationToken)
    {
        _sessions.TryRemove(sessionId, out _);
        return Task.FromResult(OperationResult.Success());
    }

    public async Task<OperationResult<ITerminalChannel>> OpenTerminalChannelAsync(SshSessionInstanceId id, TerminalSize size, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_sessions.TryGetValue(id, out var state))
        {
            var options = await _channelSettings.ReadAsync(state.OriginalOverrides, token, state.ProfileId).ConfigureAwait(false);
            if (!options.Succeeded) return OperationResult<ITerminalChannel>.Failure(options.Error!);
            lock (state)
            {
                if (_sessions.ContainsKey(id))
                {
                    var channel = new FakeTerminalChannel(id, options.Value);
                    state.Channels.Add(channel.Id, channel);
                    return OperationResult<ITerminalChannel>.Success(channel);
                }
            }
        }
        return OperationResult<ITerminalChannel>.Failure(new SshError(SshErrorKind.Validation, "SSH session was not found."));
    }

    public Task<OperationResult> CloseTerminalChannelAsync(SshSessionInstanceId id, TerminalChannelId channel, CancellationToken token)
    {
        if (_sessions.TryGetValue(id, out var state))
            lock (state)
            {
                state.Channels.Remove(channel);
                if (state.Channels.Count == 0) _sessions.TryRemove(id, out _);
            }
        return Task.FromResult(OperationResult.Success());
    }

    private sealed record FakeSessionState(SshProfileId ProfileId, ConnectionRoute Route, TerminalProfile? OriginalOverrides)
    {
        public Dictionary<TerminalChannelId, FakeTerminalChannel> Channels { get; } = [];
    }

    public sealed class FakeTerminalChannel : ITerminalChannel
    {
        public TerminalChannelId Id { get; } = TerminalChannelId.New();
        private readonly List<byte> _input = new();

        public FakeTerminalChannel(SshSessionInstanceId sessionId, TerminalChannelSettings? settings = null)
        {
            SessionId = sessionId;
            Settings = settings ?? TerminalChannelSettings.Resolve(null, null);
        }

        public SshSessionInstanceId SessionId { get; }
        public TerminalChannelSettings Settings { get; }

        public TerminalSize LastSize { get; private set; } = new(80, 24);

        public IReadOnlyList<byte> Input => _input;

        public Task<OperationResult<int>> ReadAsync(Memory<byte> output, CancellationToken cancellationToken)
        {
            var bytes = "AtomSSH fake terminal ready.\n"u8.ToArray();
            var count = Math.Min(bytes.Length, output.Length);
            bytes.AsMemory(0, count).CopyTo(output);
            return Task.FromResult(OperationResult<int>.Success(count));
        }

        public Task<OperationResult> SendAsync(ReadOnlyMemory<byte> input, CancellationToken cancellationToken)
        {
            _input.AddRange(input.ToArray());
            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> ResizeAsync(TerminalSize size, CancellationToken cancellationToken)
        {
            LastSize = size;
            return Task.FromResult(OperationResult.Success());
        }
    }
}
