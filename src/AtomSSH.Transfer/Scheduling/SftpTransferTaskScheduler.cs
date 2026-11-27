using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Transfer.Scheduling;

public sealed partial class SftpTransferTaskScheduler(
    ISshProfileRepository profiles, ISftpFileTransfer fileTransfer, ITransferStateStore stateStore,
    IEnumerable<ITransferProgressObserver>? observers = null, ITransferExecutionOwner? owner = null) : ITransferTaskScheduler
{
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<TransferTaskId, Work> _active = [];
    private readonly Dictionary<TransferTaskId, TransferProgress> _unwritten = [];
    private bool _stopping;

    private delegate Task<OperationResult<TransferDelivery>> ExecuteTransfer(TransferStreamCopy copy, CancellationToken token);

    private sealed class Work(TransferTaskId id)
    {
        public TransferTaskId Id { get; } = id;
        public int Attempt { get; init; }
        public bool HasSlot { get; set; }
        public volatile bool PauseRequested;
        public TaskCompletionSource? PauseAcknowledged { get; set; }
        public TransferStatus Status { get; set; } = TransferStatus.Pending;
        public long Bytes { get; set; }
        public long? Total { get; set; }
        public long LastReport { get; set; }
        public long ReportedBytes { get; set; }
        public CancellationTokenSource Source { get; } = new();
        public Task Completion { get; set; } = Task.CompletedTask;
        public Task? Cancellation { get; set; }
        public bool Interrupted { get; set; }
    }

    public Task<OperationResult> SubmitAsync(SftpTransferTask task, TransferExecutionPlan plan, CancellationToken token) =>
        EnqueueAsync(task.Id, (copy, ct) => ExecuteAsync(task, plan, copy, ct), false, token);

    public Task<OperationResult> SubmitAsync(RemoteCopyTask task, TransferExecutionPlan plan, CancellationToken token) =>
        EnqueueAsync(task.Id, (copy, ct) => ExecuteAsync(task, plan, copy, ct), false, token);

    public Task<OperationResult> RetryAsync(SftpTransferTask task, TransferExecutionPlan plan, CancellationToken token) =>
        EnqueueAsync(task.Id, (copy, ct) => ExecuteAsync(task, plan, copy, ct), true, token);

    public Task<OperationResult> RetryAsync(RemoteCopyTask task, TransferExecutionPlan plan, CancellationToken token) =>
        EnqueueAsync(task.Id, (copy, ct) => ExecuteAsync(task, plan, copy, ct), true, token);

    private async Task<OperationResult> EnqueueAsync(TransferTaskId id, ExecuteTransfer execute,
        bool retry, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_stopping || _active.ContainsKey(id) || _unwritten.ContainsKey(id))
                return Invalid("Transfer cannot be queued in its current state.", id);
            var history = await stateStore.ListAsync(token).ConfigureAwait(false);
            if (!history.Succeeded) return OperationResult.Failure(history.Error!);
            var last = history.Value!.LastOrDefault(row => row.TaskId == id);
            if (retry ? last?.Status is not (TransferStatus.Failed or TransferStatus.Interrupted) || last.LastError?.Kind == SshErrorKind.DeliveryUnconfirmed : last is not null)
                return Invalid("Transfer history does not permit this operation.", id);

            var work = new Work(id) { Attempt = (last?.Attempt ?? 0) + 1, PauseRequested = _allPaused, Status = _allPaused ? TransferStatus.Paused : TransferStatus.Pending };
            var initial = new TransferProgress(id, 0, null, null, work.Status, Attempt: work.Attempt, ExecutionOwner: owner?.Id);
            var saved = await stateStore.ReplaceAsync(last, initial, token).ConfigureAwait(false);
            if (!saved.Succeeded) { work.Source.Dispose(); return saved; }
            await NotifyAsync(initial).ConfigureAwait(false);
            _active.Add(id, work);
            work.Completion = Task.Run(() => RunAsync(id, work, execute));
            return OperationResult.Success();
        }
        finally { _gate.Release(); }
    }

    public async Task<OperationResult> CancelAsync(TransferTaskId id, CancellationToken token)
    {
        Task completion;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!_active.TryGetValue(id, out var work))
                return Invalid("Transfer is no longer queued or running.", id);
            work.Cancellation ??= work.Source.CancelAsync();
            completion = work.Completion;
        }
        finally { _gate.Release(); }
        await completion.WaitAsync(token).ConfigureAwait(false);
        return OperationResult.Success();
    }

    public async Task StopAsync(CancellationToken token)
    {
        Task[] workers;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _stopping = true;
            foreach (var work in _active.Values)
            {
                if (work.Cancellation is null)
                {
                    work.Interrupted = true;
                    work.Cancellation = work.Source.CancelAsync();
                }
            }
            workers = _active.Values.Select(work => work.Completion).ToArray();
        }
        finally { _gate.Release(); }
        await Task.WhenAll(workers).WaitAsync(token).ConfigureAwait(false);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            foreach (var row in _unwritten.Values.ToArray())
            {
                var saved = await SaveAsync(row, token).ConfigureAwait(false);
                if (!saved.Succeeded) throw new IOException(saved.Error!.Summary);
                _unwritten.Remove(row.TaskId);
            }
        }
        finally { _gate.Release(); }
    }

    private async Task RunAsync(TransferTaskId id, Work work, ExecuteTransfer execute)
    {
        var token = work.Source.Token;
        OperationResult<TransferDelivery> result;
        try
        {
            await CheckpointAsync(work, token).ConfigureAwait(false);
            result = await execute((input, output, total, ct) => CopyAsync(work, input, output, total, ct), token)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var error = exception is OperationCanceledException
                ? new SshError(SshErrorKind.Cancelled, "Transfer cancelled.")
                : new SshError(SshErrorKind.Internal, "Transfer failed.", SshErrorRedactor.RedactDetail(exception.Message));
            result = OperationResult<TransferDelivery>.Failure(error);
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var status = result.Error?.Kind switch
            {
                null => TransferStatus.Succeeded,
                SshErrorKind.Network or SshErrorKind.DeliveryUnconfirmed => TransferStatus.Interrupted,
                SshErrorKind.Cancelled => work.Interrupted ? TransferStatus.Interrupted : TransferStatus.Cancelled,
                _ => TransferStatus.Failed
            };
            var row = new TransferProgress(id, result.Value?.Bytes ?? work.Bytes, result.Value?.Bytes ?? work.Total, null, status, result.Error, result.Value?.Path, Attempt: work.Attempt);
            _unwritten[id] = row;
            var saved = await SaveAsync(row, CancellationToken.None).ConfigureAwait(false);
            if (saved.Succeeded) _unwritten.Remove(id);
        }
        finally
        {
            _active.Remove(id);
            work.PauseAcknowledged?.TrySetResult();
            WakeWorkers();
            _gate.Release();
            if (work.Cancellation is not null) await work.Cancellation.ConfigureAwait(false);
            work.Source.Dispose();
        }
    }

    private async Task<OperationResult<TransferDelivery>> ExecuteAsync(SftpTransferTask task, TransferExecutionPlan plan, TransferStreamCopy copy, CancellationToken token)
    {
        var profile = await profiles.GetAsync(task.ProfileId, token).ConfigureAwait(false);
        if (!profile.Succeeded || profile.Value is null)
            return OperationResult<TransferDelivery>.Failure(profile.Error ?? new SshError(SshErrorKind.Validation, "SSH profile was not found."));
        return task.Direction == TransferDirection.Upload
            ? await fileTransfer.UploadAsync(profile.Value, plan.SourceRoute, task.LocalPath, task.RemotePath, task.OverwritePolicy, token, copy).ConfigureAwait(false)
            : await fileTransfer.DownloadAsync(profile.Value, plan.SourceRoute, task.RemotePath, task.LocalPath, task.OverwritePolicy, token, copy).ConfigureAwait(false);
    }

    private async Task<OperationResult<TransferDelivery>> ExecuteAsync(RemoteCopyTask task, TransferExecutionPlan plan, TransferStreamCopy copy, CancellationToken token)
    {
        if (task.Mode != RemoteCopyMode.LocalRelay || plan.TargetRoute is null)
            return OperationResult<TransferDelivery>.Failure(new SshError(SshErrorKind.Validation, "Remote copy requires a relay and two routes."));
        var source = await profiles.GetAsync(task.SourceProfileId, token).ConfigureAwait(false);
        var target = await profiles.GetAsync(task.TargetProfileId, token).ConfigureAwait(false);
        if (source.Value is null || target.Value is null)
            return OperationResult<TransferDelivery>.Failure(source.Error ?? target.Error ?? new SshError(SshErrorKind.Validation, "SSH profile was not found."));
        var input = await fileTransfer.OpenReadAsync(source.Value, plan.SourceRoute, task.SourcePath, token).ConfigureAwait(false);
        if (!input.Succeeded) return OperationResult<TransferDelivery>.Failure(input.Error!);
        await using var reader = input.Value!;
        var output = await fileTransfer.OpenWriteAsync(target.Value, plan.TargetRoute, task.TargetPath, task.OverwritePolicy, token)
            .ConfigureAwait(false);
        if (!output.Succeeded) return OperationResult<TransferDelivery>.Failure(output.Error!);
        await using var writer = output.Value!;
        var bytes = await copy(reader.Stream, writer.Stream, reader.Length, token).ConfigureAwait(false);
        var committed = await writer.CommitAsync(token).ConfigureAwait(false);
        return committed.Succeeded
            ? OperationResult<TransferDelivery>.Success(new TransferDelivery(bytes, committed.Value.Value))
            : OperationResult<TransferDelivery>.Failure(committed.Error!);
    }

    private async Task<OperationResult> SaveAsync(TransferProgress row, CancellationToken token)
    {
        if (row.Status is TransferStatus.Pending or TransferStatus.Running or TransferStatus.Paused)
            row = row with { ExecutionOwner = owner?.Id };
        var saved = await stateStore.SaveAsync(row, token).ConfigureAwait(false);
        if (saved.Succeeded) await NotifyAsync(row).ConfigureAwait(false);
        return saved;
    }

    private async Task NotifyAsync(TransferProgress row)
    {
        if (observers is null) return;
        foreach (var observer in observers)
            await observer.OnSavedAsync(row).ConfigureAwait(false);
    }

    private static OperationResult Invalid(string message, TransferTaskId id) =>
        OperationResult.Failure(new SshError(SshErrorKind.Validation, message, id.Value.ToString()));
}
