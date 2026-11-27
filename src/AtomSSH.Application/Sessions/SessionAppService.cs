using AtomSSH.Application.Common;
using AtomSSH.Application.Profiles;
using AtomSSH.Core.Network;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Sessions;

public sealed class SessionAppService
{
    private readonly ProfileReferenceCoordinator _references;
    private readonly ISshProfileRepository _profiles;
    private readonly IConnectionRoutePlanner _routePlanner;
    private readonly ISshSessionRuntime _sessionRuntime;
    private readonly IDiagnosticLog? _log;
    private readonly IConnectionHistory? _history;
    private readonly IHostKeyTrustStore? _trustStore;

    public SessionAppService(
        ISshProfileRepository profiles,
        IConnectionRoutePlanner routePlanner,
        ISshSessionRuntime sessionRuntime,
        IHostKeyTrustStore? trustStore = null, IConnectionHistory? history = null, IDiagnosticLog? log = null,
        ProfileReferenceCoordinator? references = null)
    {
        _references = references ?? new();
        _log = log;
        _history = history;
        _profiles = profiles;
        _routePlanner = routePlanner;
        _sessionRuntime = sessionRuntime;
        _trustStore = trustStore;
    }

    public Task<OperationResult<SshSessionInstanceId>> OpenTerminalAsync(
        SshProfileId profileId,
        CancellationToken cancellationToken) => OpenAsync(profileId, null, null, cancellationToken);

    public Task<OperationResult<SshSessionInstanceId>> OpenTerminalAsync(SshProfile host,
        CancellationToken cancellationToken, bool temporary = false, ConnectionRoute? selectedRoute = null) =>
        OpenAsync(host.Id, temporary ? host : null, selectedRoute, cancellationToken);

    private async Task<OperationResult<SshSessionInstanceId>> OpenAsync(SshProfileId profileId, SshProfile? temporaryHost,
        ConnectionRoute? selectedRoute, CancellationToken cancellationToken)
    {
        var id = SshSessionInstanceId.New();
        var admission = temporaryHost is null
            ? _references.BeginUse((profileId, new ProfileReference(ProfileReferenceKind.SshSession, id.Value)))
            : null;
        if (admission is { Succeeded: false }) return OperationResult<SshSessionInstanceId>.Failure(admission.Error!);
        using var pending = admission?.Value;
        var host = temporaryHost;
        if (host is null)
        {
            var saved = await _profiles.GetAsync(profileId, cancellationToken).ConfigureAwait(false);
            if (!saved.Succeeded || saved.Value is null)
                return OperationResult<SshSessionInstanceId>.Failure(
                    saved.Error ?? ApplicationErrors.NotFound("SSH profile was not found.", profileId.Value.ToString()));
            host = saved.Value;
        }
        var valid = ProfileValidation.Validate(host);
        if (!valid.Succeeded) return OperationResult<SshSessionInstanceId>.Failure(valid.Error!);
        var start = DateTimeOffset.UtcNow;
        var route = selectedRoute is null ? await _routePlanner.PlanAsync(new ConnectionRoutePlanningRequest(host), cancellationToken).ConfigureAwait(false)
            : selectedRoute.Target == host.Endpoint ? OperationResult<ConnectionRoute>.Success(selectedRoute)
            : OperationResult<ConnectionRoute>.Failure(new(SshErrorKind.Validation, "Target changed after route selection."));
        var result = route.Succeeded ? await _sessionRuntime.OpenTerminalAsync(host, route.Value!, cancellationToken, id).ConfigureAwait(false)
            : OperationResult<SshSessionInstanceId>.Failure(route.Error!);
        if (_log is not null)
            await _log.WriteAsync(DiagnosticAction.TerminalConnection, result.Succeeded ? result.Value.Value : null, result.Error?.Kind, CancellationToken.None).ConfigureAwait(false);
        if (temporaryHost is null && _history is not null)
        {
            var entry = new ConnectionHistoryEntry(id.Value, host.Id.Value, start,
                result.Succeeded ? null : DateTimeOffset.UtcNow, result.Succeeded ? "Connected" : result.Error!.Kind.ToString());
            await _history.SaveAsync(entry, CancellationToken.None).ConfigureAwait(false);
        }
        return result;
    }

    public async Task<OperationResult> CloseAsync(SshSessionInstanceId sessionId, CancellationToken cancellationToken)
    {
        var before = await _sessionRuntime.GetSnapshotAsync(sessionId, cancellationToken).ConfigureAwait(false);
        var closed = await _sessionRuntime.CloseAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (closed.Succeeded && before.Value is { } snapshot) await EndHistoryAsync(snapshot).ConfigureAwait(false);
        return closed;
    }

    private Task EndHistoryAsync(SshSessionSnapshot snapshot) =>
        _history?.EndAsync(snapshot.ProfileId.Value, snapshot.Id.Value) ?? Task.CompletedTask;

    public Task<OperationResult<List<ConnectionHistoryEntry>>> HistoryAsync(SshProfileId host, CancellationToken token) =>
        _history?.ListAsync(host.Value, token) ?? Task.FromResult(OperationResult<List<ConnectionHistoryEntry>>.Success([]));

    public Task<OperationResult<ITerminalChannel>> GetChannelAsync(SshSessionInstanceId sessionId, CancellationToken token) =>
        _sessionRuntime.GetTerminalChannelAsync(sessionId, token);

    public Task<OperationResult<ITerminalChannel>> OpenSplitAsync(SshSessionInstanceId sessionId, TerminalSize size, CancellationToken token) =>
        _sessionRuntime.OpenTerminalChannelAsync(sessionId, size, token);

    public async Task<OperationResult> CloseChannelAsync(SshSessionInstanceId sessionId, TerminalChannelId channelId, CancellationToken token)
    {
        var before = await _sessionRuntime.GetSnapshotAsync(sessionId, token).ConfigureAwait(false);
        var closed = await _sessionRuntime.CloseTerminalChannelAsync(sessionId, channelId, token).ConfigureAwait(false);
        if (closed.Succeeded && before.Value is { } snapshot && !(await _sessionRuntime.GetSnapshotAsync(sessionId, token).ConfigureAwait(false)).Succeeded)
            await EndHistoryAsync(snapshot).ConfigureAwait(false);
        return closed;
    }

    public async Task<OperationResult> ConfirmHostKeyAsync(HostKeyObservation observation, CancellationToken token)
    {
        if (_trustStore is null)
            return OperationResult.Failure(new(SshErrorKind.Configuration, "The known-hosts store is unavailable."));
        var saved = await _trustStore.ConfirmAsync(observation, token).ConfigureAwait(false);
        return saved.Succeeded ? OperationResult.Success() : OperationResult.Failure(saved.Error!);
    }

    public Task<OperationResult<SshSessionSnapshot>> GetSnapshotAsync(
        SshSessionInstanceId sessionId,
        CancellationToken cancellationToken)
    {
        return _sessionRuntime.GetSnapshotAsync(sessionId, cancellationToken);
    }

    public Task<OperationResult<IReadOnlyList<SshSessionSnapshot>>> ListSnapshotsAsync(CancellationToken cancellationToken)
    {
        return _sessionRuntime.ListSnapshotsAsync(cancellationToken);
    }
}
