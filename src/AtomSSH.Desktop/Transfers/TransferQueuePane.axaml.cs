using AtomSSH.Application.Transfers;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Desktop.Hosts;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AtomSSH.Desktop.Transfers;

public partial class TransferQueuePane : UserControl
{
    private TransferAppService _transfers = null!;
    private IHostKeyReview _identity = null!;
    private HostLibraryViewModel _library = null!;
    private CancellationToken _lifetime;
    private Task<bool>? _reading;
    private bool _showRows;
    private bool _dirty;
    private int _running, _queued, _failed;
    private int? _limit;
    internal event Action<string>? SummaryChanged;
    internal void ApplyLimit(int limit) { _limit = limit; PublishSummary(); }

    private void PublishSummary()
    {
        var capacity = _limit is { } limit ? $"{_running}/{limit}" : _running.ToString();
        var summary = string.Format(TextFor("TransferSummary"), capacity, _queued, _failed);
        QueueStatus.Text = summary;
        SummaryChanged?.Invoke(summary);
    }
    internal sealed record Row(TransferQueueItem Item, string Owner, string State, string Path);
    public TransferQueuePane() => InitializeComponent();

    internal void Bind(TransferAppService transfers, HostLibraryViewModel library, IHostKeyReview identity, CancellationToken lifetime) =>
        (_transfers, _library, _identity, _lifetime) = (transfers, library, identity, lifetime);
    private static string TextFor(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    private string Host(SshProfileId id) => _library.FindHost(id)?.Name ?? id.Value.ToString();
    private async void ClearCompleted(object? sender, RoutedEventArgs e)
    {
        try
        {
            var result = await _transfers.ClearCompletedAsync(_lifetime);
            this.ShowResult(result.Error, TextFor("OperationCompleted"), Detail);
            NotifyChange();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }
    private static string Describe(TransferProgress row)
    {
        var label = TextFor("Transfer" + row.Status);
        if (row.Status != TransferStatus.Running) return label;
        if (row.CommitPending) return TextFor("Committing");
        var eta = row.TotalBytes is { } size && row.BytesPerSecond is > 0
            ? TimeSpan.FromSeconds(Math.Min((size - row.BytesTransferred) / row.BytesPerSecond.Value, TimeSpan.FromDays(365).TotalSeconds)).ToString(@"hh\:mm\:ss")
            : TextFor("Estimating");
        return $"{label} · {row.BytesTransferred:N0} B · {row.BytesPerSecond ?? 0:N0} B/s · {eta}";
    }
    private void Refresh(object? sender, RoutedEventArgs e) => NotifyChange();

    internal async void NotifyChange() => await RequestRefresh(false);
    internal Task<bool> LoadPageAsync() => RequestRefresh(true);

    private Task<bool> RequestRefresh(bool showRows)
    {
        if (_transfers is null || _lifetime.IsCancellationRequested) return Task.FromResult(false);
        _showRows |= showRows;
        _dirty = true;
        return _reading ??= ReadQueueAsync();
    }

    private async Task<bool> ReadQueueAsync()
    {
        // Coalesce a burst of progress events and share the next snapshot with a page opener.
        await Task.Yield();
        _dirty = false;
        try
        {
            var query = await _transfers.ListQueueAsync(_lifetime);
            if (_lifetime.IsCancellationRequested) return false;
            if (!query.Succeeded) { QueueStatus.Text = query.Error!.Summary; return false; }
            var items = query.Value!;
            _running = items.Count(i => i.Progress.Status == TransferStatus.Running);
            _queued = items.Count(i => i.Progress.Status == TransferStatus.Pending);
            _failed = items.Count(i => i.Progress.Status is TransferStatus.Failed or TransferStatus.Interrupted);
            PublishSummary();
            if (!_showRows && !IsVisible) return true;
            var selected = (TaskList.SelectedItem as Row)?.Item.Progress.TaskId;
            var rows = items.Select(item => new Row(item, item.Transfer is { } task
                ? $"{TextFor(task.Direction.ToString())} · {Host(task.ProfileId)}"
                : $"{Host(item.Copy!.SourceProfileId)} → {Host(item.Copy.TargetProfileId)}",
                Describe(item.Progress), $"{item.Source} → {item.Destination}")).ToArray();
            TaskList.ItemsSource = rows;
            TaskList.SelectedItem = rows.FirstOrDefault(row => row.Item.Progress.TaskId == selected);
            ToggleAllButton.Content = TextFor(_transfers.AllPaused ? "ResumeAll" : "PauseAll");
            return true;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return false; }
        finally
        {
            _reading = null;
            _showRows = false;
            if (_dirty && !_lifetime.IsCancellationRequested) NotifyChange();
        }
    }

    private void Selected(object? sender, SelectionChangedEventArgs e)
    {
        var item = (TaskList.SelectedItem as Row)?.Item;
        SelectedActions.IsVisible = item is not null;
        CancelTask.IsEnabled = item?.Progress.Status is TransferStatus.Pending or TransferStatus.Running or TransferStatus.Paused;
        PauseTask.IsEnabled = CancelTask.IsEnabled;
        PauseTask.Content = TextFor(item?.Progress.Status == TransferStatus.Paused ? "ResumeTransfer" : "PauseTransfer");
        RetryTask.IsEnabled = item?.Progress.Status is TransferStatus.Failed or TransferStatus.Interrupted
            && item.Progress.LastError?.Kind != SshErrorKind.DeliveryUnconfirmed;
        Detail.Text = item?.Progress.LastError?.Summary;
        Verification.IsVisible = item?.Progress.LastError?.Kind == SshErrorKind.DeliveryUnconfirmed;
        if (Verification.IsVisible) VerifiedPath.Text = item!.Progress.LastError?.Detail ?? item.Destination;
    }

    private async void ConfirmDelivered(object? sender, RoutedEventArgs e) => await VerifyDelivery(VerifiedPath.Text ?? "");
    private async void ConfirmMissing(object? sender, RoutedEventArgs e) => await VerifyDelivery(null);
    private async Task VerifyDelivery(string? path)
    {
        if (TaskList.SelectedItem is not Row row) return;
        try
        {
            var result = await _transfers.ConfirmDeliveryAsync(row.Item, path, _lifetime);
            this.ShowResult(result.Error, TextFor(path is null ? "DeliveryMissing" : "DeliveryPresent"), Detail);
            NotifyChange();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }
    private async void CancelSelected(object? sender, RoutedEventArgs e) => await ActAsync(false);
    private async void RetrySelected(object? sender, RoutedEventArgs e) => await ActAsync(true);
    private async void ToggleAll(object? sender, RoutedEventArgs e) =>
        await ChangePauseAsync(null, !_transfers.AllPaused);

    private async void ToggleSelected(object? sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is Row row)
            await ChangePauseAsync(row.Item.Progress.TaskId, row.Item.Progress.Status != TransferStatus.Paused);
    }

    private async Task ChangePauseAsync(TransferTaskId? id, bool paused)
    {
        try
        {
            var result = await _transfers.SetPausedAsync(id, paused, _lifetime);
            this.ShowResult(result.Error, TextFor(paused ? "TransferPaused" : "TransferResumed"), Detail);
            NotifyChange();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }

    private async Task ActAsync(bool retry)
    {
        if (TaskList.SelectedItem is not Row row) return;
        try
        {
            var item = row.Item;
            if (retry && item.Progress.LastError?.HostKey is { } observation)
            {
                var trusted = await _identity.ReviewAsync(observation, _lifetime);
                if (trusted.Error?.Kind == SshErrorKind.Cancelled) return;
                if (!trusted.Succeeded) { this.ShowResult(trusted.Error, TextFor("Saved"), Detail); return; }
            }
            var result = !retry ? await _transfers.CancelAsync(item.Progress.TaskId, _lifetime)
                : item.Transfer is { } task ? await _transfers.RetrySftpTransferAsync(task, _lifetime)
                : await _transfers.RetryRemoteCopyAsync(item.Copy!, _lifetime);
            this.ShowResult(result.Error, TextFor(retry ? "Queued" : "TransferCancelled"), Detail);
            NotifyChange();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }
}
