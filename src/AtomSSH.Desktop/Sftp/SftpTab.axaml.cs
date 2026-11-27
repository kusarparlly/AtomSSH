using AtomSSH.Application.Sessions;
using AtomSSH.Application.Sftp;
using AtomSSH.Application.Transfers;
using AtomSSH.Application.Settings;
using AtomSSH.Core.Transfers;
using AtomSSH.Desktop.Hosts;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Sftp;
using AtomSSH.Core.ValueObjects;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtomSSH.Desktop.Sftp;

public partial class SftpTab : UserControl
{
    private readonly SftpAppService _sftp = null!;
    private readonly SessionAppService _sessions = null!;
    private readonly TransferAppService _transfers = null!;
    private readonly SettingsAppService _settings = null!;
    private readonly HostLibraryViewModel _library = null!;
    private readonly ConnectionRoute? _route;
    private readonly CancellationTokenSource _lifetime = null!;
    private readonly SemaphoreSlim _operation = new(1);
    private ISftpDirectorySession? _browser;
    private HostKeyObservation? _challenge;
    private string _localPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private RemotePath _remotePath;
    private FileSystemInfo[] _localEntries = [];
    private IReadOnlyList<SftpItem> _remoteEntries = [];
    private Task? _closing;
    internal Action<WorkspaceOpenState>? OpenStateChanged { get; set; }
    internal Action? ClosingTab { get; set; }
    internal readonly HashSet<TransferTaskId> SubmittedTasks = [];
    public SshProfile Profile { get; } = null!;
    public event Action<SftpTab>? Removed;

    public SftpTab()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, FileShortcut, RoutingStrategies.Tunnel);
        ConfigureDrag(LocalList);
        ConfigureDrag(RemoteList);
        SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Height < 330;
            LocalMore.IsVisible = RemoteMore.IsVisible = compact;
            LocalActions.IsVisible = RemoteActions.IsVisible = !compact;
        };
    }

    internal SftpTab(SftpAppService sftp, SessionAppService sessions, TransferAppService transfers, SettingsAppService settings, HostLibraryViewModel library,
        SshProfile profile, ConnectionRoute? route, SftpDirectoryHistory directoryHistory, CancellationToken windowToken) : this()
    {
        _localHistory = directoryHistory.Local;
        _remoteHistory = directoryHistory.ForHost(profile);
        MarkSortedColumn(LocalHeader, _localSort);
        MarkSortedColumn(RemoteHeader, _remoteSort);
        SubmitPolicy.ItemsSource = new[] { TextFor("UseDefault"), TextFor("PolicyRename"), TextFor("PolicyOverwrite"), TextFor("PolicyFail") };
        SubmitPolicy.SelectedIndex = 0;
        _sftp = sftp;
        _sessions = sessions;
        _transfers = transfers;
        _settings = settings;
        _library = library;
        Profile = profile;
        _route = route;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(windowToken);
    }

    private void ShowFileActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control button) button.ContextMenu?.Open(button);
    }

    private static string TextFor(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    private void Status(string text) => StatusLine.Text = $"SFTP · {Profile.Name} · {text}";

    internal Task OpenAsync() => RunAsync(ConnectAsync);

    private async Task ConnectAsync(CancellationToken token)
    {
        OpenStateChanged?.Invoke(WorkspaceOpenState.Opening);
        _challenge = null;
        TrustPanel.IsVisible = RetryButton.IsVisible = Browser.IsVisible = false;
        Status(TextFor("Connecting"));
        _browser?.Dispose();
        _browser = null;
        var result = await _sftp.OpenAsync(Profile.Id, _route, token);
        if (!result.Succeeded)
        {
            if (!token.IsCancellationRequested) ShowFailure(result.Error!);
            return;
        }
        _browser = result.Value!;
        token.ThrowIfCancellationRequested();
        Browser.IsVisible = true;
        OpenStateChanged?.Invoke(WorkspaceOpenState.Ready);
        await ReadRemoteAsync(_browser.Home, token);
        await ReadLocalAsync(_localPath, token);
    }

    private void ShowFailure(SshError error)
    {
        Status($"{TextFor("ConnectFailed")} · {error.Summary}");
        RetryButton.IsVisible = true;
        _challenge = error.HostKey;
        OpenStateChanged?.Invoke(_challenge is null ? WorkspaceOpenState.Disconnected : WorkspaceOpenState.WaitingForInput);
        if (_challenge is not { } observation) return;
        var (heading, description) = HostKeyPrompt.Describe(observation);
        TrustText.Text = $"{heading}\n{description}";
        TrustPanel.IsVisible = true;
    }

    private async void ConfirmTrust(object? sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        if (_challenge is not { } observation) return;
        TrustPanel.IsVisible = false;
        _challenge = null;
        var result = await _sessions.ConfirmHostKeyAsync(observation, token);
        if (result.Succeeded)
            await ConnectAsync(token);
        else if (!token.IsCancellationRequested)
            ShowFailure(result.Error!);
    });

    private async Task ReadLocalAsync(string path, CancellationToken token)
    {
        try
        {
            var directory = new DirectoryInfo(Path.GetFullPath(path, _localPath));
            var items = await Task.Run(() => directory.EnumerateFileSystemInfos().Select(entry =>
            {
                token.ThrowIfCancellationRequested();
                return entry;
            }).ToArray(), token);
            token.ThrowIfCancellationRequested();
            _localPath = Path.TrimEndingDirectorySeparator(directory.FullName);
            _localHistory.Visit(_localPath);
            LocalPathInput.Text = _localPath;
            _localEntries = items;
            SortLocal();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            LocalPathInput.Text = _localPath;
            Status($"{TextFor("LocalFiles")} · {ex.Message}");
        }
    }

    private async Task ReadRemoteAsync(RemotePath path, CancellationToken token)
    {
        var result = await _browser!.ListAsync(path, token);
        token.ThrowIfCancellationRequested();
        if (!result.Succeeded)
        {
            RemotePathInput.Text = _remotePath.Value ?? path.Value;
            Status(result.Error!.Summary);
            RetryButton.IsVisible = true;
            return;
        }
        var directory = path.Value.TrimEnd('/');
        _remotePath = new RemotePath(directory.Length == 0 ? "/" : directory);
        RemotePathInput.Text = _remotePath.Value;
        _remoteHistory.Visit(_remotePath.Value);
        _remoteEntries = result.Value!;
        SortRemote();
        var available = await _browser.GetAvailableBytesAsync(path, token);
        token.ThrowIfCancellationRequested();
        Capacity.Text = available.Succeeded ? string.Format(TextFor("AvailableBytes"), available.Value) : TextFor("CapacityUnavailable");
        RetryButton.IsVisible = false;
        Status(TextFor(_remoteEntries.Count == 0 ? "DirectoryEmpty" : "Connected"));
    }

    private void SortLocal()
    {
        var selected = (LocalList.SelectedItem as FileSystemInfo)?.FullName;
        object Key(FileSystemInfo entry) => _localSort.Column switch
        {
            FileSortColumn.Size => entry is FileInfo file ? FileSize(file) : 0L,
            FileSortColumn.Modified => entry.LastWriteTimeUtc,
            _ => entry.Name
        };
        var grouped = _localEntries.OrderByDescending(entry => entry is DirectoryInfo);
        var sorted = (_localSort.Descending ? grouped.ThenByDescending(Key) : grouped.ThenBy(Key)).ThenBy(entry => entry.Name).ToArray();
        LocalList.ItemsSource = sorted;
        LocalList.SelectedItem = sorted.FirstOrDefault(entry => entry.FullName == selected);
    }
    private static long FileSize(FileInfo file)
    {
        try { return file.Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return -1; }
    }

    private void SortRemote()
    {
        var selected = (RemoteList.SelectedItem as SftpItem)?.Path;
        object Key(SftpItem file) => _remoteSort.Column switch
        {
            FileSortColumn.Size => file.Size,
            FileSortColumn.Modified => file.ModifiedAt,
            FileSortColumn.Permissions => file.Permissions,
            _ => file.Name
        };
        var grouped = _remoteEntries.OrderByDescending(entry => entry.Kind == SftpItemKind.Directory);
        var sorted = (_remoteSort.Descending ? grouped.ThenByDescending(Key) : grouped.ThenBy(Key)).ThenBy(entry => entry.Name).ToArray();
        RemoteList.ItemsSource = sorted;
        RemoteList.SelectedItem = sorted.FirstOrDefault(entry => entry.Path == selected);
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_lifetime.IsCancellationRequested || !await _operation.WaitAsync(0)) return;
        try
        {
            Browser.IsEnabled = RetryButton.IsEnabled = ConfirmTrustButton.IsEnabled = false;
            await action(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        finally
        {
            Browser.IsEnabled = RetryButton.IsEnabled = ConfirmTrustButton.IsEnabled = true;
            _operation.Release();
        }
    }

    private async void LocalActivated(object? sender, TappedEventArgs e)
    {
        if (LocalList.SelectedItem is DirectoryInfo item)
            await RunAsync(token => ReadLocalAsync(item.FullName, token));
    }
    private async void RemoteActivated(object? sender, TappedEventArgs e)
    {
        if (RemoteList.SelectedItem is SftpItem { Kind: SftpItemKind.Directory or SftpItemKind.SymbolicLink } item)
            await RunAsync(token => ReadRemoteAsync(item.Path, token));
    }
    private async void LocalParent(object? sender, RoutedEventArgs e) =>
        await RunAsync(token => ReadLocalAsync(Directory.GetParent(_localPath)?.FullName ?? _localPath, token));
    private async void RemoteParent(object? sender, RoutedEventArgs e)
    {
        var parent = ParentPath(_remotePath.Value ?? "/", remote: true) ?? "/";
        await RunAsync(token => ReadRemoteAsync(new RemotePath(parent), token));
    }
    private async void RefreshLocal(object? sender, RoutedEventArgs e) => await RunAsync(token => ReadLocalAsync(_localPath, token));
    private async void RefreshRemote(object? sender, RoutedEventArgs e) => await RunAsync(token => ReadRemoteAsync(_remotePath, token));
    private void SelectionUpdated(object? sender, SelectionChangedEventArgs e)
    {
        UploadButton.IsEnabled = LocalList.SelectedItem is FileInfo && _remotePath.Value is not null;
        DownloadButton.IsEnabled = RemoteList.SelectedItem is SftpItem { Kind: SftpItemKind.File };
    }
    private void FileShortcut(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || !Browser.IsEffectivelyVisible || !Browser.IsEnabled ||
            CopyPanel.IsVisible || FileActionPanel.IsVisible) return;
        if (e.Key == Key.F5 && UploadButton.IsEnabled) { e.Handled = true; Upload(this, new RoutedEventArgs()); }
        else if (e.Key == Key.F6 && DownloadButton.IsEnabled) { e.Handled = true; Download(this, new RoutedEventArgs()); }
    }

    private async void Upload(object? sender, RoutedEventArgs e)
    {
        if (LocalList.SelectedItem is FileInfo local)
            await SubmitAsync(TransferDirection.Upload, local.FullName, new RemotePath($"{_remotePath.Value.TrimEnd('/')}/{local.Name}"));
    }
    private async void Download(object? sender, RoutedEventArgs e)
    {
        if (RemoteList.SelectedItem is not SftpItem { Kind: SftpItemKind.File } remote) return;
        await DownloadAsync(remote, _localPath);
    }
    private async Task DownloadAsync(SftpItem remote, string directory)
    {
        if (remote.Name is "." or ".." || remote.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            Path.GetFileName(remote.Name) != remote.Name)
        {
            Status(TextFor("InvalidLocalName"));
            return;
        }
        await SubmitAsync(TransferDirection.Download, Path.Combine(directory, remote.Name), remote.Path);
    }
    private Task SubmitAsync(TransferDirection direction, string local, RemotePath remote) => RunAsync(async token =>
    {
        var settings = await _settings.GetAsync(token);
        if (!settings.Succeeded) { Status(settings.Error!.Summary); return; }
        var task = new SftpTransferTask(TransferTaskId.New(), Profile.Id, direction, new LocalPath(local), remote,
            SubmitPolicy.SelectedIndex > 0 ? CopyPolicies[SubmitPolicy.SelectedIndex - 1] : settings.Value!.DefaultOverwritePolicy, DateTimeOffset.UtcNow, TransferStatus.Pending);
        var submitted = await _transfers.CreateSftpTransferAsync(task, token, _browser!.Route);
        if (submitted.Succeeded) SubmittedTasks.Add(task.Id);
        this.ShowResult(submitted.Error, TextFor("Queued"));
        Status(submitted.Succeeded ? TextFor("Queued") : submitted.Error!.Summary);
    });
    private async void Retry(object? sender, RoutedEventArgs e) => await OpenAsync();
    private async void CloseTab(object? sender, RoutedEventArgs e) => await CloseAsync();

    internal Task CloseAsync() => _closing ??= ReleaseAsync();

    private async Task ReleaseAsync()
    {
        ClosingTab?.Invoke();
        _lifetime.Cancel();
        await _operation.WaitAsync();
        try { _browser?.Dispose(); }
        finally
        {
            _browser = null;
            _lifetime.Dispose();
            _operation.Release();
            Removed?.Invoke(this);
        }
    }
}
