using System.Diagnostics;
using AtomSSH.Application.Settings;
using AtomSSH.Core.Settings;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.Transfers;
using AtomUI.Desktop.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AtomSSH.Desktop.Settings;

public partial class TransferSettingsPane : UserControl
{
    private static readonly TransferOverwritePolicy[] Policies =
        [TransferOverwritePolicy.Rename, TransferOverwritePolicy.Overwrite, TransferOverwritePolicy.FailIfExists];
    private AtomSSH.Desktop.Localization.DesktopStrings _strings = null!;
    internal void BindAppearance(AtomSSH.Desktop.Localization.DesktopStrings strings, AtomSSH.Infrastructure.Configuration.AtomSshDataDirectory directory)
    {
        _strings = strings;
        ConfigPath.Text = directory.RootPath;
        LogPath.Text = directory.LogsDirectory;
    }
    private IDisposable? _sectionScrollAnimation;

    private void SectionClick(object? sender, NavMenuItemClickEventArgs e)
    {
        if (e.NavMenuItem.ItemKey?.Value is not { } name || this.FindControl<StackPanel>(name) is not { } section) return;
        StopSectionScroll();
        var start = SectionScroll.Offset.Y;
        var target = section.Bounds.Top;
        if (!SectionNavigation.IsMotionEnabled || Math.Abs(target - start) < 1)
        {
            SectionScroll.Offset = new Vector(0, target);
            return;
        }

        var elapsed = Stopwatch.StartNew();
        _sectionScrollAnimation = DispatcherTimer.Run(() =>
        {
            if (!IsEffectivelyVisible) { _sectionScrollAnimation = null; return false; }
            var progress = Math.Min(1, elapsed.Elapsed.TotalMilliseconds / 180);
            SectionScroll.Offset = new Vector(0, target + (start - target) * Math.Pow(1 - progress, 3));
            if (progress < 1) return true;
            _sectionScrollAnimation = null;
            return false;
        }, TimeSpan.FromMilliseconds(16));
    }

    private void StopSectionScroll()
    {
        _sectionScrollAnimation?.Dispose();
        _sectionScrollAnimation = null;
    }

    private void InterruptSectionScroll(object? sender, RoutedEventArgs e)
    {
        if (_sectionScrollAnimation is null) return;
        StopSectionScroll();
        UpdateCurrentSection();
    }

    private void UpdateCurrentSection()
    {
        if (_sectionScrollAnimation is not null || SectionScroll.Viewport.Height <= 0) return;
        var current = SectionContent.Children.LastOrDefault(section => section.Bounds.Top <= SectionScroll.Offset.Y + 1);
        if (current is not null && SectionNavigation.SelectedItem?.ItemKey?.Value != current.Name)
            SectionNavigation.SelectedItem = SectionNavigation.Items.OfType<NavMenuNode>().Single(node => node.ItemKey?.Value == current.Name);
    }
    private async void CopyChanged(object? sender, RoutedEventArgs e) => await SaveAsync();
    internal event Action<int>? LimitChanged;
    internal event Action? LanguageChanged;
    private SettingsAppService _settings = null!;
    private ApplicationSettings? _saved;
    private CancellationToken _token;
    private bool _busy;
    public TransferSettingsPane()
    {
        InitializeComponent();
        SectionNavigation.SelectedItem = (NavMenuNode)SectionNavigation.Items[0]!;
        SectionScroll.ScrollChanged += (_, _) => UpdateCurrentSection();
        SectionScroll.AddHandler(PointerWheelChangedEvent, InterruptSectionScroll, RoutingStrategies.Tunnel);
        SectionScroll.AddHandler(PointerPressedEvent, InterruptSectionScroll, RoutingStrategies.Tunnel);
        SectionScroll.AddHandler(KeyDownEvent, InterruptSectionScroll, RoutingStrategies.Tunnel);
        VersionNumber.Text = typeof(DesktopApplication).Assembly.GetName().Version?.ToString(3);
    }

    private async void PickLogFolder(object? sender, RoutedEventArgs e)
    {
        if (_saved is null || _busy) return;
        var folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = false, Title = TextFor("LogDirectory") });
        if (folders.Count == 0 || !folders[0].Path.IsFile) return;
        using var folder = folders[0];
        LogPath.Text = folder.Path.LocalPath;
        await SaveAsync();
    }

    internal async Task ApplyImportedAsync()
    {
        if (await LoadAsync() && _saved is not null) await ApplyAsync(_saved);
    }

    private void RefreshOptionLabels(ApplicationSettings settings)
    {
        LanguageChoice.ItemsSource = new[] { TextFor("FollowSystem"), "简体中文", "English" };
        LanguageChoice.SelectedIndex = settings.Language switch { "zh-CN" => 1, "en-US" => 2, _ => 0 };
        ThemeChoice.ItemsSource = new[] { TextFor("FollowSystem"), TextFor("Light"), TextFor("Dark") };
        ThemeChoice.SelectedIndex = settings.ThemeName switch { "Dark" => 2, "Light" => 1, _ => 0 };
        Policy.ItemsSource = new[] { TextFor("PolicyRename"), TextFor("PolicyOverwrite"), TextFor("PolicyFail") };
        Policy.SelectedIndex = Array.IndexOf(Policies, settings.DefaultOverwritePolicy);
        FingerprintMode.ItemsSource = new[] { TextFor("TrustFirstUse"), TextFor("AskEveryConnection") };
        FingerprintMode.SelectedIndex = settings.ConfirmEachSshConnection ? 1 : 0;
        var builtIn = TerminalChannelSettings.Resolve(null, null);
        var defaultLabel = TextFor("TerminalSourceBuiltIn");
        EncodingChoice.ItemsSource = new[] { $"{defaultLabel} ({builtIn.Encoding.Value})", "utf-8", "gb18030", "iso-8859-1" }
            .Concat(settings.DefaultEncoding is { } encoding ? [encoding] : Array.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        EncodingChoice.SelectedIndex = settings.DefaultEncoding is null ? 0 : EncodingChoice.Items.Cast<string>()
            .ToList().FindIndex(name => name.Equals(settings.DefaultEncoding, StringComparison.OrdinalIgnoreCase));
        TerminalThemeChoice.ItemsSource = new[] { $"{defaultLabel} ({TextFor(builtIn.Theme.Value)})", TextFor("Light"), TextFor("Dark") };
        TerminalThemeChoice.SelectedIndex = settings.TerminalTheme switch { "Light" => 1, "Dark" => 2, _ => 0 };
        FontChoice.PlaceholderText = $"{defaultLabel} ({builtIn.FontFamily.Value})";
        SizeChoice.PlaceholderText = $"{defaultLabel} ({builtIn.FontSize.Value})";
        ScrollChoice.PlaceholderText = $"{defaultLabel} ({builtIn.ScrollbackLines.Value})";
    }

    private async Task ApplyAsync(ApplicationSettings updated)
    {
        var culture = AtomSSH.Desktop.Localization.DesktopStrings.ResolveCulture(updated.Language);
        var changed = _strings.Culture != culture;
        await _strings.LoadAsync(culture, _token);
        _strings.Theme = updated.ThemeName;
        _strings.CopyOnSelect = updated.CopyOnSelect;
        ((DesktopApplication)Avalonia.Application.Current!).ApplyPreferences(_strings);
        LimitChanged?.Invoke(updated.MaxConcurrentTransfers);
        if (changed) LanguageChanged?.Invoke();
    }
    internal void Bind(SettingsAppService settings, CancellationToken token) => (_settings, _token) = (settings, token);
    private static string TextFor(string key) => (string)Avalonia.Application.Current!.Resources[key]!;

    internal async Task<bool> LoadAsync()
    {
        if (_busy) return false;
        _busy = true;
        IsEnabled = false;
        try
        {
            var loaded = await _settings.GetAsync(_token);
            if (!loaded.Succeeded) { Feedback.Text = loaded.Error!.Summary; return false; }
            _saved = loaded.Value!;
            RefreshOptionLabels(_saved);

            FontChoice.Text = _saved.TerminalFont; SizeChoice.Text = _saved.TerminalFontSize.ToString(); ScrollChoice.Text = _saved.ScrollbackLines.ToString();
            LogPath.Text = _saved.LogDirectory ?? Path.Combine(ConfigPath.Text!, "logs");
            CopySelected.IsChecked = _saved.CopyOnSelect;
            Limit.Text = _saved.MaxConcurrentTransfers.ToString();

            Feedback.Text = null;
            return true;
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { return false; }
        finally { IsEnabled = true; _busy = false; }
    }

    private async void LimitCommitted(object? sender, RoutedEventArgs e) => await SaveAsync();
    private async void LimitKey(object? sender, KeyEventArgs e) { if (e.Key == Key.Enter) await SaveAsync(); }
    private async void PolicyChanged(object? sender, SelectionChangedEventArgs e) => await SaveAsync();

    private async Task SaveAsync()
    {
        if (_busy || _saved is null || _token.IsCancellationRequested || Policy.SelectedIndex < 0) return;
        if (!int.TryParse(Limit.Text, out var limit) || limit < 1 ||
            !string.IsNullOrWhiteSpace(SizeChoice.Text) && !double.TryParse(SizeChoice.Text, out _) ||
            !string.IsNullOrWhiteSpace(ScrollChoice.Text) && !int.TryParse(ScrollChoice.Text, out _))
        {
            var message = TextFor("PositiveNumber");
            if (Feedback.Text != message) this.ShowMessage(message, MessageType.Warning);
            Feedback.Text = message;
            return;
        }
        var logDirectory = LogPath.Text == Path.Combine(ConfigPath.Text!, "logs") ? null : LogPath.Text;
        var draft = _saved with
        {
            LogDirectory = logDirectory,
            MaxConcurrentTransfers = limit,
            DefaultOverwritePolicy = Policies[Policy.SelectedIndex],
            ConfirmEachSshConnection = FingerprintMode.SelectedIndex == 1,
            Language = LanguageChoice.SelectedIndex switch { 1 => "zh-CN", 2 => "en-US", _ => null },
            ThemeName = ThemeChoice.SelectedIndex switch { 1 => "Light", 2 => "Dark", _ => "System" },
            CopyOnSelect = CopySelected.IsChecked == true,
            DefaultEncoding = EncodingChoice.SelectedIndex > 0 ? (string?)EncodingChoice.SelectedItem : null,
            TerminalTheme = TerminalThemeChoice.SelectedIndex switch { 1 => "Light", 2 => "Dark", _ => null },
            TerminalFont = string.IsNullOrWhiteSpace(FontChoice.Text) ? null : FontChoice.Text.Trim(),
            TerminalFontSize = double.TryParse(SizeChoice.Text, out var fontSize) ? fontSize : null,
            ScrollbackLines = int.TryParse(ScrollChoice.Text, out var scroll) ? scroll : null
        };
        if (draft == _saved) { Feedback.Text = null; return; }
        _busy = true;
        IsEnabled = false;
        try
        {
            var saved = await _settings.SaveAsync(draft, _token);
            if (saved.Succeeded)
            {
                var languageChanged = _saved.Language != draft.Language;
                await ApplyAsync(draft);
                _saved = draft;
                if (languageChanged) RefreshOptionLabels(draft);
            }
            this.ShowResult(saved.Error, TextFor("SettingsSaved"), Feedback);
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        finally { IsEnabled = true; _busy = false; }
    }
}
