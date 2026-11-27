using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Profiles;

public sealed class ProfileAppService
{
    private readonly ProfileReferenceCoordinator _references;
    private readonly IProfileGroupRepository? _groups;
    private readonly AtomSSH.Core.Monitoring.IMonitorPanelStore? _monitor;
    private readonly INetworkInventoryStore? _inventory;
    private readonly ISshProfileRepository _profiles;
    private readonly ICredentialStore? _credentials;
    private readonly IPortForwardProfileRepository? _portForwardProfiles;
    private readonly ITransferTaskStore? _transferTasks;
    private readonly ITransferStateStore? _transferStates;

    public ProfileAppService(
        ISshProfileRepository profiles,
        ISshSessionRuntime? sessions = null,
        IPortForwardProfileRepository? portForwardProfiles = null,
        IPortForwardRuntime? portForwardRuntime = null,
        ITransferTaskStore? transferTasks = null,
        ITransferStateStore? transferStates = null,
        ICredentialStore? credentials = null,
        ISftpBrowser? sftp = null, IProfileGroupRepository? groups = null, AtomSSH.Core.Monitoring.IMonitorPanelStore? monitor = null,
        INetworkInventoryStore? inventory = null,
        ProfileReferenceCoordinator? references = null)
    {
        (_groups, _monitor, _inventory) = (groups, monitor, inventory);
        _references = references ?? new(sessions: sessions, browsers: sftp, forwards: portForwardRuntime);
        _profiles = profiles;
        _credentials = credentials;
        _portForwardProfiles = portForwardProfiles;
        _transferTasks = transferTasks;
        _transferStates = transferStates;
    }

    public Task<OperationResult<IReadOnlyList<SshProfile>>> ListAsync(CancellationToken cancellationToken)
    {
        return _profiles.ListAsync(cancellationToken);
    }

    public Task<OperationResult<SshProfile?>> GetAsync(SshProfileId id, CancellationToken cancellationToken)
    {
        return _profiles.GetAsync(id, cancellationToken);
    }

    public async Task<OperationResult> SaveAsync(SshProfile profile, CancellationToken cancellationToken)
    {
        var validation = ProfileValidation.Validate(profile);
        if (!validation.Succeeded)
            return validation;

        var admission = profile.JumpHostProfileId is { } jump
            ? _references.BeginUse((jump, new ProfileReference(ProfileReferenceKind.JumpHost, profile.Id.Value, profile.Name)))
            : null;
        if (admission is { Succeeded: false }) return OperationResult.Failure(admission.Error!);
        using var pending = admission?.Value;
        if (profile.JumpHostProfileId is { } jumpId)
        {
            var jumpHost = await _profiles.GetAsync(jumpId, cancellationToken)
                .ConfigureAwait(false);
            if (!jumpHost.Succeeded)
            {
                return OperationResult.Failure(jumpHost.Error!);
            }

            if (jumpHost.Value is null)
            {
                return OperationResult.Failure(new SshError(
                    SshErrorKind.Validation,
                    "SSH profile jump host was not found.",
                    jumpId.Value.ToString()));
            }
        }

        if (_credentials is null)
            return OperationResult.Failure(new SshError(SshErrorKind.Configuration, "Credential catalog is unavailable."));

        var credentials = await _credentials.ListAsync(cancellationToken).ConfigureAwait(false);
        if (!credentials.Succeeded)
            return OperationResult.Failure(credentials.Error!);
        var credential = credentials.Value!.FirstOrDefault(item => item.Ref == profile.CredentialRef);
        if (credential is null || !ProfileValidation.Accepts(profile.AuthMethod, credential.Kind))
            return ProfileValidation.Invalid(nameof(profile.CredentialRef), "Select an existing credential matching the authentication method.");

        return await _profiles.SaveAsync(profile, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult> DeleteAsync(SshProfileId id, CancellationToken cancellationToken)
    {
        var reservation = _references.BeginDelete(id);
        if (!reservation.Succeeded) return OperationResult.Failure(reservation.Error!);
        using var lease = reservation.Value;
        var referenceCheck = await EnsureProfileIsNotReferencedAsync(id, cancellationToken).ConfigureAwait(false);
        if (!referenceCheck.Succeeded)
        {
            return referenceCheck;
        }

        return await _profiles.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<SshProfileId, OperationResult>> DeleteConfirmedAsync(
        IReadOnlyCollection<SshProfileId> confirmed, CancellationToken token)
    {
        var ids = confirmed.Distinct().ToArray();
        var results = new Dictionary<SshProfileId, OperationResult>();
        foreach (var id in ids)
            results.Add(id, await DeleteAsync(id, token).ConfigureAwait(false));
        return results;
    }

    public async Task<OperationResult<List<SshProfileGroup>>> GroupsAsync(CancellationToken token)
    {
        if (_groups is not null) return await _groups.ListAsync(token).ConfigureAwait(false);
        var profiles = await _profiles.ListAsync(token).ConfigureAwait(false);
        if (!profiles.Succeeded) return OperationResult<List<SshProfileGroup>>.Failure(profiles.Error!);
        return OperationResult<List<SshProfileGroup>>.Success(profiles.Value!.Select(p => p.Group).OfType<SshProfileGroup>()
            .DistinctBy(g => g.Name, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Name).ToList());
    }
    public Task<OperationResult> ChangeGroupAsync(SshProfileGroup group, bool delete, CancellationToken token)
    {
        if (_groups is null) return GroupStoreUnavailable();
        return delete ? _groups.RemoveAsync(group, token) : _groups.SaveAsync(group, token);
    }

    public Task<OperationResult> RenameGroupAsync(SshProfileGroup group, string name, CancellationToken token) =>
        _groups?.RenameAsync(group, name, token) ?? GroupStoreUnavailable();

    private static Task<OperationResult> GroupStoreUnavailable() =>
        Task.FromResult(OperationResult.Failure(new(SshErrorKind.Configuration, "Group store unavailable.")));

    public async Task<OperationResult> EnsureProfileIsNotReferencedAsync(SshProfileId id, CancellationToken token)
    {
        var result = await ReviewDeletionAsync([id], token).ConfigureAwait(false);
        if (!result.Succeeded) return OperationResult.Failure(result.Error!);
        var review = result.Value![0];
        return review.CanDelete ? OperationResult.Success() : OperationResult.Failure(new SshError(
            SshErrorKind.Validation, review.Exists ? "SSH profile is still referenced." : "SSH profile no longer exists.")
            { DeletionReview = review });
    }

    public async Task<OperationResult<IReadOnlyList<ProfileDeletionReview>>> ReviewDeletionAsync(
        IReadOnlyCollection<SshProfileId> selection, CancellationToken token)
    {
        var ids = selection.Distinct().ToArray();
        var references = ids.ToDictionary(id => id, _ => new List<ProfileReference>());
        var runtime = await _references.SnapshotAsync(ids, token).ConfigureAwait(false);
        if (!runtime.Succeeded) return Failure(runtime.Error!);
        foreach (var entry in runtime.Value!)
            if (references.TryGetValue(entry.Host, out var list)) list.Add(entry.Reference);
        void Add(SshProfileId profile, ProfileReferenceKind kind, Guid owner, string? name = null)
        {
            if (references.TryGetValue(profile, out var list)) list.Add(new(kind, owner, name));
        }

        var profiles = await _profiles.ListAsync(token).ConfigureAwait(false);
        if (!profiles.Succeeded) return Failure(profiles.Error!);
        var existing = profiles.Value!.Select(profile => profile.Id).ToHashSet();
        foreach (var profile in profiles.Value!)
            if (profile.JumpHostProfileId is { } jump) Add(jump, ProfileReferenceKind.JumpHost, profile.Id.Value, profile.Name);

        if (_monitor != null)
        {
            var panels = await _monitor.ReadAsync(token).ConfigureAwait(false);
            if (!panels.Succeeded) return Failure(panels.Error!);
            foreach (var panel in panels.Value!)
                foreach (var id in ids.Where(id => panel.Hosts.ContainsKey(id.Value)))
                    Add(id, ProfileReferenceKind.MonitorPanel, panel.Id, panel.Name);
        }
        if (_inventory != null)
        {
            var spaces = await _inventory.ListSpacesAsync(token).ConfigureAwait(false);
            if (!spaces.Succeeded) return Failure(spaces.Error!);
            foreach (var space in spaces.Value!)
            {
                var nodes = await _inventory.ListNodesAsync(space.Id, token).ConfigureAwait(false);
                if (!nodes.Succeeded) return Failure(nodes.Error!);
                foreach (var node in nodes.Value!)
                    if (node.ProfileId is { } id) Add(id, ProfileReferenceKind.NetworkNode, node.Id.Value, node.Name);
            }
        }
        if (_portForwardProfiles != null)
        {
            var rules = await _portForwardProfiles.ListAsync(token).ConfigureAwait(false);
            if (!rules.Succeeded) return Failure(rules.Error!);
            foreach (var rule in rules.Value!) Add(rule.ProfileId, ProfileReferenceKind.ForwardRule, rule.Id, rule.Name);
        }
        if (_transferTasks != null)
        {
            var sftp = await _transferTasks.ListSftpAsync(token).ConfigureAwait(false);
            if (!sftp.Succeeded) return Failure(sftp.Error!);
            var copies = await _transferTasks.ListRemoteCopyAsync(token).ConfigureAwait(false);
            if (!copies.Succeeded) return Failure(copies.Error!);
            var states = await GetTransferStatusesAsync(token).ConfigureAwait(false);
            if (!states.Succeeded) return Failure(states.Error!);
            foreach (var task in sftp.Value!)
                if (IsTransferBlocking(task.Id, task.Status, states.Value!))
                    Add(task.ProfileId, task.Direction == TransferDirection.Upload ? ProfileReferenceKind.Upload : ProfileReferenceKind.Download,
                        task.Id.Value, task.RemotePath.Value);
            foreach (var task in copies.Value!)
            {
                if (!IsTransferBlocking(task.Id, task.Status, states.Value!)) continue;
                Add(task.SourceProfileId, ProfileReferenceKind.CopySource, task.Id.Value, task.SourcePath.Value);
                Add(task.TargetProfileId, ProfileReferenceKind.CopyTarget, task.Id.Value, task.TargetPath.Value);
            }
        }
        return OperationResult<IReadOnlyList<ProfileDeletionReview>>.Success(ids.Select(id =>
            new ProfileDeletionReview(id, existing.Contains(id), references[id].DistinctBy(reference => (reference.Kind, reference.Id)).ToArray())).ToArray());

        static OperationResult<IReadOnlyList<ProfileDeletionReview>> Failure(SshError error) =>
            OperationResult<IReadOnlyList<ProfileDeletionReview>>.Failure(error);
    }

    private async Task<OperationResult<Dictionary<TransferTaskId, TransferStatus>>> GetTransferStatusesAsync(CancellationToken cancellationToken)
    {
        if (_transferStates is null)
        {
            return OperationResult<Dictionary<TransferTaskId, TransferStatus>>.Success([]);
        }

        var states = await _transferStates.ListAsync(cancellationToken).ConfigureAwait(false);
        if (!states.Succeeded)
        {
            return OperationResult<Dictionary<TransferTaskId, TransferStatus>>.Failure(states.Error!);
        }

        return OperationResult<Dictionary<TransferTaskId, TransferStatus>>.Success(states.Value!
            .ToDictionary(progress => progress.TaskId, progress => progress.Status));
    }

    private static bool IsTransferBlocking(
        TransferTaskId taskId,
        TransferStatus taskStatus,
        Dictionary<TransferTaskId, TransferStatus> statesById)
    {
        var current = statesById.GetValueOrDefault(taskId, taskStatus);
        return current is TransferStatus.Pending or TransferStatus.Running or TransferStatus.Paused or TransferStatus.Interrupted;
    }

}
