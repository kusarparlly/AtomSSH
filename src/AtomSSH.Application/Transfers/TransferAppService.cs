using AtomSSH.Application.Common;
using AtomSSH.Application.Profiles;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Transfers;

public sealed record TransferQueueItem(TransferProgress Progress, SftpTransferTask? Transfer, RemoteCopyTask? Copy)
{
    public string Source => Transfer is { } task
        ? task.Direction == TransferDirection.Upload ? task.LocalPath.Value : task.RemotePath.Value
        : Copy!.SourcePath.Value;
    public string Destination => Progress.DeliveredPath ?? (Transfer is { } task
        ? task.Direction == TransferDirection.Upload ? task.RemotePath.Value : task.LocalPath.Value
        : Copy!.TargetPath.Value);
}

public sealed class TransferAppService
{
    private readonly ISshProfileRepository _profiles;
    private readonly IConnectionRoutePlanner _routePlanner;
    private readonly ITransferTaskStore _taskStore;
    private readonly ITransferStateStore _stateStore;
    private readonly ITransferTaskScheduler _scheduler;
    private readonly ITransferExecutionOwner? _owner;
    private readonly ProfileReferenceCoordinator _references;

    public TransferAppService(
        ISshProfileRepository profiles,
        IConnectionRoutePlanner routePlanner,
        ITransferTaskStore taskStore,
        ITransferStateStore stateStore,
        ITransferTaskScheduler scheduler, ITransferExecutionOwner? owner = null, ProfileReferenceCoordinator? references = null)
    {
        _profiles = profiles;
        _owner = owner;
        _references = references ?? new();
        _routePlanner = routePlanner;
        _taskStore = taskStore;
        _stateStore = stateStore;
        _scheduler = scheduler;
    }

    public Task<OperationResult<IReadOnlyList<TransferProgress>>> ListStateAsync(CancellationToken cancellationToken)
    {
        return _stateStore.ListAsync(cancellationToken);
    }

    public async Task<OperationResult<TransferTaskId>> CreateSftpTransferAsync(
        SftpTransferTask task,
        CancellationToken cancellationToken,
        ConnectionRoute? selectedRoute = null)
    {
        var validation = ValidateSftpTask(task);
        if (!validation.Succeeded)
        {
            return OperationResult<TransferTaskId>.Failure(validation.Error!);
        }
        var admission = Reserve(task);
        if (!admission.Succeeded) return OperationResult<TransferTaskId>.Failure(admission.Error!);
        using var lease = admission.Value;

        var profile = await _profiles.GetAsync(task.ProfileId, cancellationToken).ConfigureAwait(false);
        if (!profile.Succeeded || profile.Value is null)
        {
            return OperationResult<TransferTaskId>.Failure(
                profile.Error ?? ApplicationErrors.NotFound("SSH profile was not found.", task.ProfileId.Value.ToString()));
        }

        if (selectedRoute is not null && selectedRoute.Target != profile.Value.Endpoint)
            return OperationResult<TransferTaskId>.Failure(new SshError(SshErrorKind.Validation, "Host address changed."));
        var route = selectedRoute is null
            ? await _routePlanner.PlanAsync(new ConnectionRoutePlanningRequest(profile.Value), cancellationToken).ConfigureAwait(false)
            : OperationResult<ConnectionRoute>.Success(selectedRoute);
        if (!route.Succeeded || route.Value is null)
        {
            return OperationResult<TransferTaskId>.Failure(route.Error!);
        }

        var save = await _taskStore.SaveAsync(task, cancellationToken).ConfigureAwait(false);
        if (!save.Succeeded)
        {
            return OperationResult<TransferTaskId>.Failure(save.Error!);
        }

        var submit = await _scheduler.SubmitAsync(
            task,
            new TransferExecutionPlan(task.Id, route.Value),
            cancellationToken).ConfigureAwait(false);

        return submit.Succeeded
            ? OperationResult<TransferTaskId>.Success(task.Id)
            : OperationResult<TransferTaskId>.Failure(submit.Error!);
    }

    public async Task<OperationResult<TransferTaskId>> CreateRemoteCopyAsync(
        RemoteCopyTask task,
        CancellationToken cancellationToken,
        ConnectionRoute? sourceRouteSnapshot = null)
    {
        var validation = ValidateRemoteCopyTask(task);
        if (!validation.Succeeded)
        {
            return OperationResult<TransferTaskId>.Failure(validation.Error!);
        }
        var admission = Reserve(task);
        if (!admission.Succeeded) return OperationResult<TransferTaskId>.Failure(admission.Error!);
        using var lease = admission.Value;

        var source = await _profiles.GetAsync(task.SourceProfileId, cancellationToken).ConfigureAwait(false);
        if (!source.Succeeded || source.Value is null)
        {
            return OperationResult<TransferTaskId>.Failure(
                source.Error ?? ApplicationErrors.NotFound("Source SSH profile was not found.", task.SourceProfileId.Value.ToString()));
        }

        var target = await _profiles.GetAsync(task.TargetProfileId, cancellationToken).ConfigureAwait(false);
        if (!target.Succeeded || target.Value is null)
        {
            return OperationResult<TransferTaskId>.Failure(
                target.Error ?? ApplicationErrors.NotFound("Target SSH profile was not found.", task.TargetProfileId.Value.ToString()));
        }

        if (sourceRouteSnapshot is not null && sourceRouteSnapshot.Target != source.Value.Endpoint)
            return OperationResult<TransferTaskId>.Failure(new SshError(SshErrorKind.Validation, "Source host address changed."));
        var sourceRoute = sourceRouteSnapshot is null
            ? await _routePlanner.PlanAsync(new ConnectionRoutePlanningRequest(source.Value), cancellationToken).ConfigureAwait(false)
            : OperationResult<ConnectionRoute>.Success(sourceRouteSnapshot);
        if (!sourceRoute.Succeeded || sourceRoute.Value is null)
        {
            return OperationResult<TransferTaskId>.Failure(sourceRoute.Error!);
        }

        var targetRoute = await _routePlanner.PlanAsync(new ConnectionRoutePlanningRequest(target.Value), cancellationToken)
            .ConfigureAwait(false);
        if (!targetRoute.Succeeded || targetRoute.Value is null)
        {
            return OperationResult<TransferTaskId>.Failure(targetRoute.Error!);
        }

        var save = await _taskStore.SaveAsync(task, cancellationToken).ConfigureAwait(false);
        if (!save.Succeeded)
        {
            return OperationResult<TransferTaskId>.Failure(save.Error!);
        }

        var submit = await _scheduler.SubmitAsync(
            task,
            new TransferExecutionPlan(task.Id, sourceRoute.Value, targetRoute.Value),
            cancellationToken).ConfigureAwait(false);

        return submit.Succeeded
            ? OperationResult<TransferTaskId>.Success(task.Id)
            : OperationResult<TransferTaskId>.Failure(submit.Error!);
    }

    public Task<OperationResult> CancelAsync(TransferTaskId taskId, CancellationToken cancellationToken)
    {
        return _scheduler.CancelAsync(taskId, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => _scheduler.StopAsync(cancellationToken);
    public bool AllPaused => _scheduler.AllPaused;

    public Task<OperationResult> SetPausedAsync(TransferTaskId? taskId, bool paused, CancellationToken token) =>
        _scheduler.SetPausedAsync(taskId, paused, token);

    public Task<OperationResult> ConfirmDeliveryAsync(TransferQueueItem item, string? verifiedDestination, CancellationToken token)
    {
        var row = item.Progress;
        if (row.Status != TransferStatus.Interrupted || row.LastError?.Kind != SshErrorKind.DeliveryUnconfirmed)
            return Task.FromResult(OperationResult.Failure(new SshError(SshErrorKind.Validation, "Transfer does not require verification.")));
        var confirmed = verifiedDestination is not null;
        if (confirmed && string.IsNullOrWhiteSpace(verifiedDestination)) return Task.FromResult(OperationResult.Failure(new SshError(SshErrorKind.Validation, "Enter the verified final path.")));
        return _stateStore.ReplaceAsync(row, row with
        {
            Status = confirmed ? TransferStatus.Succeeded : TransferStatus.Interrupted,
            CommitPending = false,
            DeliveredPath = verifiedDestination,
            LastError = confirmed ? null : new(SshErrorKind.Network, "User verified that the transfer was not delivered.")
        }, token);
    }

    public async Task<OperationResult> ClearCompletedAsync(CancellationToken token)
    {
        var states = await _stateStore.ListAsync(token).ConfigureAwait(false);
        if (!states.Succeeded) return OperationResult.Failure(states.Error!);
        foreach (var row in states.Value!.Where(row => row.Status == TransferStatus.Succeeded && !row.Hidden))
        {
            var result = await _stateStore.ReplaceAsync(row, row with { Hidden = true }, token).ConfigureAwait(false);
            if (!result.Succeeded) return result;
        }
        return OperationResult.Success();
    }

    public async Task<OperationResult> RecoverInterruptedAsync(CancellationToken token)
    {
        var states = await _stateStore.ListAsync(token).ConfigureAwait(false);
        if (!states.Succeeded) return OperationResult.Failure(states.Error!);
        foreach (var row in states.Value!.Where(row => row.Status is TransferStatus.Pending or TransferStatus.Running or TransferStatus.Paused))
        {
            if (row.ExecutionOwner is { } owner && _owner?.IsAlive(owner) == true) continue;
            var uncertain = row.CommitPending || row.Attempt == 0 && row.Status == TransferStatus.Running;
            var result = await _stateStore.ReplaceAsync(row, row with
            {
                Status = TransferStatus.Interrupted,
                BytesPerSecond = null,
                LastError = new(uncertain ? SshErrorKind.DeliveryUnconfirmed : SshErrorKind.Network, "Previous transfer stopped. Review the destination before retrying.")
            }, token).ConfigureAwait(false);
            if (!result.Succeeded) return result;
        }
        return OperationResult.Success();
    }

    public async Task<OperationResult<IReadOnlyList<TransferQueueItem>>> ListQueueAsync(CancellationToken token)
    {
        var states = await _stateStore.ListAsync(token).ConfigureAwait(false);
        if (!states.Succeeded) return OperationResult<IReadOnlyList<TransferQueueItem>>.Failure(states.Error!);
        var transfers = await _taskStore.ListSftpAsync(token).ConfigureAwait(false);
        if (!transfers.Succeeded) return OperationResult<IReadOnlyList<TransferQueueItem>>.Failure(transfers.Error!);
        var copies = await _taskStore.ListRemoteCopyAsync(token).ConfigureAwait(false);
        if (!copies.Succeeded) return OperationResult<IReadOnlyList<TransferQueueItem>>.Failure(copies.Error!);
        var byId = transfers.Value!.ToDictionary(task => task.Id);
        var copiesById = copies.Value!.ToDictionary(task => task.Id);
        var items = states.Value!.Where(row => !row.Hidden).Select(row => new TransferQueueItem(row, byId.GetValueOrDefault(row.TaskId),
                copiesById.GetValueOrDefault(row.TaskId)))
            .Where(item => item.Transfer is not null || item.Copy is not null)
            .OrderByDescending(item => item.Transfer?.CreatedAt ?? item.Copy!.CreatedAt).ToArray();
        return OperationResult<IReadOnlyList<TransferQueueItem>>.Success(items);
    }

    public async Task<OperationResult> RetrySftpTransferAsync(
        SftpTransferTask task,
        CancellationToken cancellationToken)
    {
        var history = await _taskStore.ListSftpAsync(cancellationToken).ConfigureAwait(false);
        if (!history.Succeeded) return OperationResult.Failure(history.Error!);
        if (history.Value!.FirstOrDefault(saved => saved.Id == task.Id) is not { } original)
            return OperationResult.Failure(ApplicationErrors.NotFound("Transfer was not found.", task.Id.Value.ToString()));
        task = original;
        var validation = ValidateSftpTask(task);
        if (!validation.Succeeded)
        {
            return validation;
        }
        var admission = Reserve(task);
        if (!admission.Succeeded) return OperationResult.Failure(admission.Error!);
        using var lease = admission.Value;

        var profile = await _profiles.GetAsync(task.ProfileId, cancellationToken).ConfigureAwait(false);
        if (!profile.Succeeded || profile.Value is null)
        {
            return OperationResult.Failure(
                profile.Error ?? ApplicationErrors.NotFound("SSH profile was not found.", task.ProfileId.Value.ToString()));
        }

        var route = await _routePlanner.PlanAsync(new ConnectionRoutePlanningRequest(profile.Value), cancellationToken)
            .ConfigureAwait(false);
        if (!route.Succeeded || route.Value is null)
        {
            return OperationResult.Failure(route.Error!);
        }

        return await _scheduler.RetryAsync(task, new TransferExecutionPlan(task.Id, route.Value), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<OperationResult> RetryRemoteCopyAsync(
        RemoteCopyTask task,
        CancellationToken cancellationToken)
    {
        var history = await _taskStore.ListRemoteCopyAsync(cancellationToken).ConfigureAwait(false);
        if (!history.Succeeded) return OperationResult.Failure(history.Error!);
        if (history.Value!.FirstOrDefault(saved => saved.Id == task.Id) is not { } original)
            return OperationResult.Failure(ApplicationErrors.NotFound("Transfer was not found.", task.Id.Value.ToString()));
        task = original;
        var validation = ValidateRemoteCopyTask(task);
        if (!validation.Succeeded)
        {
            return validation;
        }
        var admission = Reserve(task);
        if (!admission.Succeeded) return OperationResult.Failure(admission.Error!);
        using var lease = admission.Value;

        var source = await _profiles.GetAsync(task.SourceProfileId, cancellationToken).ConfigureAwait(false);
        if (!source.Succeeded || source.Value is null)
        {
            return OperationResult.Failure(
                source.Error ?? ApplicationErrors.NotFound("Source SSH profile was not found.", task.SourceProfileId.Value.ToString()));
        }

        var target = await _profiles.GetAsync(task.TargetProfileId, cancellationToken).ConfigureAwait(false);
        if (!target.Succeeded || target.Value is null)
        {
            return OperationResult.Failure(
                target.Error ?? ApplicationErrors.NotFound("Target SSH profile was not found.", task.TargetProfileId.Value.ToString()));
        }

        var sourceRoute = await _routePlanner.PlanAsync(new ConnectionRoutePlanningRequest(source.Value), cancellationToken)
            .ConfigureAwait(false);
        if (!sourceRoute.Succeeded || sourceRoute.Value is null)
        {
            return OperationResult.Failure(sourceRoute.Error!);
        }

        var targetRoute = await _routePlanner.PlanAsync(new ConnectionRoutePlanningRequest(target.Value), cancellationToken)
            .ConfigureAwait(false);
        if (!targetRoute.Succeeded || targetRoute.Value is null)
        {
            return OperationResult.Failure(targetRoute.Error!);
        }

        return await _scheduler.RetryAsync(
                task,
                new TransferExecutionPlan(task.Id, sourceRoute.Value, targetRoute.Value),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private OperationResult<IDisposable> Reserve(SftpTransferTask task) =>
        _references.BeginUse((task.ProfileId, new ProfileReference(
            task.Direction == TransferDirection.Upload ? ProfileReferenceKind.Upload : ProfileReferenceKind.Download,
            task.Id.Value, task.RemotePath.Value)));

    private OperationResult<IDisposable> Reserve(RemoteCopyTask task) =>
        _references.BeginUse(
            (task.SourceProfileId, new ProfileReference(ProfileReferenceKind.CopySource, task.Id.Value, task.SourcePath.Value)),
            (task.TargetProfileId, new ProfileReference(ProfileReferenceKind.CopyTarget, task.Id.Value, task.TargetPath.Value)));

    private static OperationResult ValidateSftpTask(SftpTransferTask task)
    {
        if (string.IsNullOrWhiteSpace(task.LocalPath.Value))
        {
            return OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "Local transfer path is required."));
        }

        if (string.IsNullOrWhiteSpace(task.RemotePath.Value))
        {
            return OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "Remote transfer path is required."));
        }

        return OperationResult.Success();
    }

    private static OperationResult ValidateRemoteCopyTask(RemoteCopyTask task)
    {
        if (task.SourceProfileId == task.TargetProfileId)
        {
            return OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "Remote copy source and target profiles must be different."));
        }

        if (string.IsNullOrWhiteSpace(task.SourcePath.Value))
        {
            return OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "Remote copy source path is required."));
        }

        if (string.IsNullOrWhiteSpace(task.TargetPath.Value))
        {
            return OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "Remote copy target path is required."));
        }

        return OperationResult.Success();
    }
}
