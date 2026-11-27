using System.Diagnostics;
using AtomSSH.Application.Credentials;
using AtomSSH.Application.Settings;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Ports;
using AtomSSH.Core.ValueObjects;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AtomSSH.Desktop.Hosts;

public partial class VaultPane : UserControl
{
    private IVaultAccess _vault = null!;
    internal AtomSSH.Core.Hosts.IKnownHostCatalog TrustCatalog { get; set; } = null!;
    private AtomSSH.Core.Hosts.KnownHostEntry[] _trusted = [];
    private CredentialMetadata[] _entries = [];
    private AtomSSH.Core.Hosts.KnownHostEntry? _forget;
    private SshProfileId[] _references = [];
    private IPrivateKeyInspector _keys = null!;
    private CredentialAppService _credentials = null!;
    private HostLibraryViewModel _library = null!;
    private SettingsAppService _settings = null!;
    private CancellationToken _token;
    private string? _filePem;
    private string? _previewedPem;
    private string? _previewedPhrase;
    private string? CurrentPem => string.IsNullOrWhiteSpace(PasteKey.Text) ? _filePem : PasteKey.Text;
    private string? _fingerprint;
    private CredentialRef[] _reviewed = [];
    private int _minutes = 15;
    private readonly Stopwatch _idle = Stopwatch.StartNew();
    public VaultPane()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            Grid.SetColumn(CredentialDrawer, e.NewSize.Width < 720 ? 0 : 1);
            CredentialDrawer.Margin = new Avalonia.Thickness(e.NewSize.Width < 720 ? 0 : 12, 0, 0, 0);
        };
    }
    private static string T(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    internal void Bind(HostLibraryWindow owner, IVaultAccess vault, IPrivateKeyInspector keys, CredentialAppService credentials,
        HostLibraryViewModel library, SettingsAppService settings, CancellationToken token)
    {
        (_vault, _keys, _credentials, _library, _settings, _token) = (vault, keys, credentials, library, settings, token);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => { if (_idle.Elapsed.TotalMinutes >= _minutes && _vault.Protected && !_vault.Locked) { _vault.Lock(); CloseDrawer(); Update(); } };
        owner.AddHandler(InputElement.KeyDownEvent, (_, _) => _idle.Restart(), RoutingStrategies.Tunnel, true);
        owner.AddHandler(InputElement.PointerPressedEvent, (_, _) => _idle.Restart(), RoutingStrategies.Tunnel, true);
        owner.AddHandler(InputElement.PointerMovedEvent, (_, _) => _idle.Restart(), RoutingStrategies.Tunnel, true);
        owner.Opened += async (_, _) =>
        {
            try { var result = await settings.GetAsync(token); _minutes = result.Value?.VaultIdleMinutes ?? 15; Update(); timer.Start(); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        };
        owner.Closed += (_, _) => { timer.Stop(); vault.Lock(); ClearKey(); Master.Text = null; };
    }
    internal void Update()
    {
        if (_vault is null) return;
        VaultState.Text = _vault.Protected ? T(_vault.Locked ? "Locked" : "Unlocked") : T("NoMasterPassword");
        Idle.Text = _minutes.ToString();
    }
    private async void SetIdle(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!int.TryParse(Idle.Text, out var minutes) || minutes < 1) { Feedback.Text = T("PositiveNumber"); return; }
        var current = await _settings.GetAsync(_token);
        if (current.Value is null) { Feedback.Text = current.Error!.Summary; return; }
        var result = await _settings.SaveAsync(current.Value with { VaultIdleMinutes = minutes }, _token);
        if (result.Succeeded) _minutes = minutes;
        this.ShowResult(result.Error, T("Saved"), Feedback);
    });
    private async void SetPassword(object? sender, RoutedEventArgs e) => await ChangeAsync(Master.Text ?? "");
    private async void DisablePassword(object? sender, RoutedEventArgs e) => await ChangeAsync(null);
    private Task ChangeAsync(string? password) => Run(async () =>
    {
        var result = await _vault.ChangePasswordAsync(password, _token);
        Master.Text = null; this.ShowResult(result.Error, T("Saved"), Feedback); Update();
    });
    private async void Unlock(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        var value = Master.Text ?? ""; Master.Text = null;
        var result = await Task.Run(() => _vault.Unlock(value), _token);
        this.ShowResult(result.Error, T("Unlocked"), Feedback); Update();
    });
    private void Lock(object? sender, RoutedEventArgs e) { CloseDrawer(); _vault.Lock(); Update(); this.ShowResult(null, T("Locked"), Feedback); }
    private void ReviewReset(object? sender, RoutedEventArgs e)
    {
        _reviewed = _library.Credentials.Select(c => c.Ref).ToArray();
        Impact.Text = T("ReviewRebuild") + Environment.NewLine + string.Join(", ", _library.Credentials.Select(c => c.Name))
            + Environment.NewLine + string.Join(", ", _library.AllHosts.Where(h => h.CredentialRef is { } c && _reviewed.Contains(c)).Select(h => h.Name));
        ResetReview.IsVisible = true;
    }
    private void CancelReset(object? sender, RoutedEventArgs e) => ResetReview.IsVisible = false;
    private async void Reset(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        var result = await _vault.RebuildAsync(_reviewed, _token);
        this.ShowResult(result.Error, T("Saved"), Feedback);
        if (result.Succeeded) { await _library.LoadAsync(_token); ResetReview.IsVisible = false; Update(); }
    });
    internal async Task<bool> LoadEntriesAsync()
    {
        var refreshed = await _library.RefreshCredentialsAsync(_token);
        if (!refreshed.Succeeded) { Feedback.Text = refreshed.Error!.Summary; return false; }
        var keys = await TrustCatalog.ListAsync(_token);
        if (!keys.Succeeded) { Feedback.Text = keys.Error!.Summary; return false; }
        Update(); FilterEntries();
        _trusted = keys.Value!.ToArray(); Trusted.ItemsSource = _trusted.Select(k => $"{k.Host.Value}:{k.Port} · {k.KeyType}").ToArray();
        return true;
    }
    private void SearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (_library is not null) FilterEntries();
    }

    private sealed record CredentialRow(string Name, string Detail);

    private void FilterEntries()
    {
        Entry.SelectedIndex = -1;
        _entries = _library.Credentials.Where(c => c.Name.Contains(CredentialSearch.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        Entry.ItemsSource = _entries.Select(c =>
        {
            var kind = c.Kind == CredentialKind.Agent ? "SSH agent" : T(c.Kind.ToString());
            var links = string.Format(T("HostReferenceCount"), _library.AllHosts.Count(h => h.CredentialRef == c.Ref));
            return new CredentialRow(c.Name, string.Join(" · ", new[] { kind, links, c.PublicFingerprint }.Where(s => !string.IsNullOrEmpty(s))));
        }).ToArray();
        Entry.IsVisible = _entries.Length > 0;
        EmptyEntries.IsVisible = _entries.Length == 0;
        EntryCount.Text = _entries.Length.ToString();
    }

    private void NewCredential(object? sender, RoutedEventArgs e) => OpenCreate(false);
    private void StartImport(object? sender, RoutedEventArgs e) => OpenCreate(true);
    private void OpenCreate(bool import)
    {
        CloseDrawer();
        CreateType.ItemsSource = new[] { T("SshKey"), T("Password") };
        CreateType.SelectedIndex = 0;
        DrawerTitle.Text = T(import ? "ImportKey" : "CredentialCreate");
        CreateForm.IsVisible = CredentialDrawer.IsVisible = true;
        EditForm.IsVisible = false;
    }

    private void ChangeType(object? sender, SelectionChangedEventArgs e)
    {
        if (KeyForm is null) return;
        ClearKey(); NewSecret.Text = null;
        KeyForm.IsVisible = CreateType.SelectedIndex == 0;
        PasswordForm.IsVisible = !KeyForm.IsVisible;
    }
    private void UsePaste(object? sender, RoutedEventArgs e) { ClearKey(); PasteKey.IsVisible = true; PasteKey.Focus(); }
    private void Dismiss(object? sender, RoutedEventArgs e) => CloseDrawer();
    internal void CloseDrawer()
    {
        Entry.SelectedIndex = -1;
        CredentialDrawer.IsVisible = EntryReview.IsVisible = ResetReview.IsVisible = false;
        _references = []; _reviewed = [];
        ClearKey(); PasteKey.IsVisible = true; Label.Text = NewSecret.Text = EntryPassword.Text = Master.Text = null;
    }
    private async void CreatePassword(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        var result = await _library.CreatePasswordAsync(Label.Text ?? "", NewSecret.Text ?? "", _token);
        this.ShowResult(result.Error, T("Saved"), Feedback);
        if (result.Succeeded) { CloseDrawer(); await LoadEntriesAsync(); }
    });
    private void EntryChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (EntryReview is null) return;
        var entry = _entries.ElementAtOrDefault(Entry.SelectedIndex);
        _references = [];
        if (entry is not null)
        {
            ClearKey(); NewSecret.Text = null;
            CreateForm.IsVisible = false;
            DrawerTitle.Text = T("EditCredential");
            EditForm.IsVisible = CredentialDrawer.IsVisible = true;
        }
        else if (EditForm.IsVisible) CredentialDrawer.IsVisible = false;
        EntryName.Text = entry?.Name; EntryPassword.Text = null; EntryPassword.IsVisible = entry?.Kind == CredentialKind.Password; EntryReview.IsVisible = false;
    }
    private async void SaveEntry(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (_entries.ElementAtOrDefault(Entry.SelectedIndex) is not { } entry) return;
        var result = await _credentials.RenameOrReplaceAsync(entry, EntryName.Text ?? "", string.IsNullOrEmpty(EntryPassword.Text) ? null : EntryPassword.Text, _token);
        this.ShowResult(result.Error, T("Saved"), Feedback);
        if (result.Succeeded) { EntryPassword.Text = null; await _library.LoadAsync(_token); await LoadEntriesAsync(); }
    });
    private async void ReviewEntry(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (_entries.ElementAtOrDefault(Entry.SelectedIndex) is not { } entry) return;
        var result = await _credentials.ReferencesAsync(entry.Ref, _token);
        if (!result.Succeeded) { Feedback.Text = result.Error!.Summary; return; }
        _references = result.Value!.Select(h => h.Id).ToArray(); Usage.Text = T("CredentialReferences") + " · " + string.Join(", ", result.Value!.Select(h => h.Name)); EntryReview.IsVisible = true;
    });
    private async void DeleteEntry(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (_entries.ElementAtOrDefault(Entry.SelectedIndex) is not { } entry) return;
        var result = await _credentials.DeleteReviewedAsync(entry.Ref, _references, _token);
        this.ShowResult(result.Error, T("Deleted"), Feedback); EntryReview.IsVisible = false;
        if (result.Succeeded) { await _library.LoadAsync(_token); await LoadEntriesAsync(); }
    });
    private void TrustChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ServerKey is null) return;
        _forget = null; var key = _trusted.ElementAtOrDefault(Trusted.SelectedIndex);
        ServerKey.Text = key is null ? null : $"{key.Fingerprint.Algorithm}:{key.Fingerprint.Value} · {key.FirstTrustedAt.LocalDateTime:g}";
    }
    private async void Forget(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (_trusted.ElementAtOrDefault(Trusted.SelectedIndex) is not { } key) return;
        if (_forget != key) { _forget = key; Feedback.Text = T("ConfirmDelete") + " · " + key.Host.Value; return; }
        var result = await TrustCatalog.ForgetAsync(key, _token);
        this.ShowResult(result.Error, T("Deleted"), Feedback); await LoadEntriesAsync();
    });
    private void ClearKey() { _filePem = _previewedPem = _previewedPhrase = _fingerprint = null; PasteKey.Text = null; Phrase.Text = null; Remember.IsChecked = false; FileName.Text = null; ImportButton.IsEnabled = false; KeyInfo.Text = null; }
    private async void PickFile(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        var provider = TopLevel.GetTopLevel(this)!.StorageProvider;
        var ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var folder = Directory.Exists(ssh) ? await provider.TryGetFolderFromPathAsync(ssh) : null;
        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, Title = T("ImportKey"), SuggestedStartLocation = folder });
        if (files.Count == 0) return;
        ClearKey();
        using var file = files[0];
        await using var stream = await file.OpenReadAsync();
        if (stream.CanSeek && stream.Length > 1024 * 1024) { Feedback.Text = T("InvalidPrivateKey"); return; }
        using var reader = new StreamReader(stream);
        _filePem = await reader.ReadToEndAsync(_token);
        PasteKey.IsVisible = false; FileName.Text = file.Name; Label.Text = file.Name;
    });
    private void Invalidate(object? sender, TextChangedEventArgs e)
    {
        if (ImportButton is not null)
        {
            if (sender == PasteKey && !string.IsNullOrEmpty(PasteKey.Text))
            {
                _filePem = null;
                FileName.Text = null;
            }
            if (_previewedPem is not null && CurrentPem == _previewedPem && Phrase.Text == _previewedPhrase) return;
            _previewedPem = _previewedPhrase = _fingerprint = null;
            ImportButton.IsEnabled = false;
            KeyInfo.Text = null;
        }
    }
    private async void Preview(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (CurrentPem is not { } pem) return;
        var pass = Phrase.Text;
        var result = await Task.Run(() => _keys.Inspect(pem, pass), _token);
        if (CurrentPem != pem || Phrase.Text != pass) return;
        _previewedPem = pem;
        _previewedPhrase = pass;
        _fingerprint = result.Value?.Fingerprint;
        ImportButton.IsEnabled = result.Succeeded;
        KeyInfo.Text = result.Succeeded ? $"{T("KeyFingerprint")} · {result.Value!.Algorithm} · {result.Value.Fingerprint}"
            : result.Error!.RequiresPrivateKeyPassphrase ? T(string.IsNullOrEmpty(pass) ? "KeyPhraseRequired" : "IncorrectKeyPhrase")
            : T("InvalidPrivateKey");
    });
    private async void Import(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (_previewedPem is null || _fingerprint is null || CurrentPem != _previewedPem || Phrase.Text != _previewedPhrase) return;
        var result = await _credentials.ImportPrivateKeyAsync(Label.Text ?? "", _previewedPem, Remember.IsChecked == true ? Phrase.Text : null, _token, !string.IsNullOrEmpty(Phrase.Text) && Remember.IsChecked != true, _fingerprint);
        this.ShowResult(result.Error, T("Saved"), Feedback);
        if (result.Succeeded) { CloseDrawer(); await _library.LoadAsync(_token); await LoadEntriesAsync(); }
    });
    private async Task Run(Func<Task> action)
    {
        if (!IsEnabled || _token.IsCancellationRequested) return;
        IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Feedback.Text = T("LoadError"); }
        finally { IsEnabled = true; }
    }
}
