using AtomSSH.Core.Results;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Transfer.Scheduling;

public sealed partial class SftpTransferTaskScheduler
{
    private int _maximum = 4;
    private volatile bool _allPaused;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool AllPaused => _allPaused;

    // Called under _gate after changing a condition checked by waiting workers.
    private void WakeWorkers()
    {
        var previous = _changed;
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }

    public async Task SetConcurrencyAsync(int maximum, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximum, 1);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try { _maximum = maximum; WakeWorkers(); }
        finally { _gate.Release(); }
    }

    public async Task<OperationResult> SetPausedAsync(TransferTaskId? id, bool paused, CancellationToken token)
    {
        var acknowledgements = new List<Task>();
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_stopping) return OperationResult.Failure(new SshError(SshErrorKind.Validation, "The transfer queue is stopping."));
            if (id.HasValue && !_active.ContainsKey(id.Value)) return Invalid("Transfer is no longer active.", id.Value);
            if (id is null) _allPaused = paused;
            foreach (var work in id.HasValue ? [_active[id.Value]] : _active.Values.ToArray())
            {
                work.PauseRequested = paused;
                if (paused && work.Status != TransferStatus.Paused)
                {
                    work.PauseAcknowledged ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    acknowledgements.Add(work.PauseAcknowledged.Task);
                }
                else if (!paused)
                {
                    work.PauseAcknowledged?.TrySetResult();
                    work.PauseAcknowledged = null;
                }
            }
            WakeWorkers();
        }
        finally { _gate.Release(); }
        await Task.WhenAll(acknowledgements).WaitAsync(token).ConfigureAwait(false);
        return OperationResult.Success();
    }

    private async Task<long> CopyAsync(Work work, Stream input, Stream output, long? total, CancellationToken token)
    {
        var buffer = new byte[81920];
        work.Total = total;
        while (true)
        {
            await CheckpointAsync(work, token).ConfigureAwait(false);
            var read = await input.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0)
            {
                var staged = await SaveAsync(new(work.Id, work.Bytes, work.Total, null, TransferStatus.Running, Attempt: work.Attempt, CommitPending: true), token).ConfigureAwait(false);
                if (!staged.Succeeded) throw new IOException(staged.Error!.Summary);
                return work.Bytes;
            }
            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            work.Bytes += read;
        }
    }

    private async Task CheckpointAsync(Work work, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (work.HasSlot && !work.PauseRequested && Environment.TickCount64 - work.LastReport < 500)
            return;
        while (true)
        {
            Task changed;
            await _gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                if (work.PauseRequested)
                {
                    work.HasSlot = false;
                    await SetWorkStatusAsync(work, TransferStatus.Paused, token).ConfigureAwait(false);
                    work.PauseAcknowledged?.TrySetResult();
                }
                else if (work.HasSlot || CanStart(work))
                {
                    work.HasSlot = true;
                    await SetWorkStatusAsync(work, TransferStatus.Running, token).ConfigureAwait(false);
                    return;
                }
                else
                    await SetWorkStatusAsync(work, TransferStatus.Pending, token).ConfigureAwait(false);
                changed = _changed.Task;
            }
            finally { _gate.Release(); }
            await changed.WaitAsync(token).ConfigureAwait(false);
        }
    }

    private bool CanStart(Work candidate) =>
        _active.Values.Count(job => job.HasSlot) < _maximum &&
        _active.Values.FirstOrDefault(job => !job.HasSlot && !job.PauseRequested && !job.Source.IsCancellationRequested) == candidate;

    private async Task SetWorkStatusAsync(Work work, TransferStatus next, CancellationToken token)
    {
        var transition = next != work.Status;
        if (!transition && next != TransferStatus.Running) return;
        var now = Environment.TickCount64;
        double? speed = !transition && now > work.LastReport
            ? (work.Bytes - work.ReportedBytes) * 1000d / (now - work.LastReport) : null;
        var saved = await SaveAsync(new TransferProgress(work.Id, work.Bytes, work.Total, speed, next, Attempt: work.Attempt), token).ConfigureAwait(false);
        if (!saved.Succeeded) throw new IOException(saved.Error!.Summary);
        work.Status = next;
        work.LastReport = now;
        work.ReportedBytes = work.Bytes;
        if (transition) WakeWorkers();
    }
}
