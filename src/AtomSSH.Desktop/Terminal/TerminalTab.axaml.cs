using ContextMenu = AtomUI.Desktop.Controls.ContextMenu;
using MenuItem = AtomUI.Desktop.Controls.MenuItem;
using AtomSSH.Application.Sessions;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using VirtualTerminal;

namespace AtomSSH.Desktop.Terminal;

internal sealed record TerminalSettingRow(string Label, string? Value, string Source);

public partial class TerminalTab : UserControl
{
    private readonly SessionAppService _sessions = null!;
    private readonly CancellationToken _windowToken;
    private readonly SemaphoreSlim _operations = new(1);
    private CancellationTokenSource? _attempt;
    private SshSessionInstanceId? _session;
    private HostKeyObservation? _challenge;
    private TaskCompletionSource<bool>? _fingerprintDecision;
    private readonly List<Pane> _panes = [];
    private Pane? _active;
    private sealed record Pane(ITerminalChannel Channel, RemoteTerminal Terminal, TerminalControl Screen,
        Border Frame, Action<SshError?> Ended);
    private bool _closed;
    private int _disconnectVersion;
    internal Action<WorkspaceOpenState>? OpenStateChanged { get; set; }
    internal Action? ClosingTab { get; set; }
    internal SshSessionInstanceId? SessionId => _session;
    internal event Action<TerminalTab, string?>? SnippetRequested;
    internal sealed record Target(string Label, ITerminalChannel Channel);
    internal IEnumerable<Target> Targets => _panes.Select((pane, i) => new Target($"{Profile.Name} · {i + 1} · {pane.Channel.Id.Value.ToString()[..8]}",
        pane.Channel));
    internal TerminalChannelId? ActiveChannel => _active?.Channel.Id;
    internal void FocusActivePane()
    {
        if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is not null) _active?.Screen.Focus();
    }
    private void ShowSnippets(object? sender, RoutedEventArgs e) => SnippetRequested?.Invoke(this, null);
    internal AtomSSH.Application.PortForwarding.PortForwardAppService? Forwards { get; set; }
    private SshSessionInstanceId? _lastSession;
    private bool _confirmDisconnect;
    internal ConnectionRoute? SelectedRoute { get; set; }
    internal bool Temporary { get; set; }
    internal event Action<SshProfile>? SaveRequested;
    internal Action<SshError>? ReportFailure { get; set; }
    internal Func<bool>? CopySelectionEnabled { get; set; }
    public SshProfile Profile { get; } = null!;
    public event Action<TerminalTab>? Removed;
    public event Action<TerminalTab, ConnectionRoute>? SftpRequested;
    private ConnectionRoute? _route;

    private void OpenSftp(object? sender, RoutedEventArgs e)
    {
        if (_route is { } route)
            SftpRequested?.Invoke(this, route);
    }

    public TerminalTab()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Inspector.Width = e.NewSize.Width < 780 ? 208 : 248;
    }

    internal TerminalTab(SessionAppService sessions, SshProfile profile, CancellationToken windowToken) : this()
    {
        _sessions = sessions;
        Profile = profile;
        _windowToken = windowToken;
    }

    private static string TextFor(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    private void Status(string key) => ConnectionStatus.Text = TextFor(key);

    internal async Task ConnectAsync()
    {
        if (_closed || !await _operations.WaitAsync(0))
            return;
        try
        {
            OpenStateChanged?.Invoke(WorkspaceOpenState.Opening);
            var version = _disconnectVersion;
            await ReleaseConnectionAsync();
            if (_closed || version != _disconnectVersion || _windowToken.IsCancellationRequested) return;
            _attempt = CancellationTokenSource.CreateLinkedTokenSource(_windowToken);
            var token = _attempt.Token;
            TrustPanel.IsVisible = ReconnectButton.IsVisible = false;
            DisconnectButton.IsVisible = true;
            Status("Connecting");
            var result = await Hosts.TabConnectionPrompt.RunAsync(this, () => Temporary || SelectedRoute is not null
                ? _sessions.OpenTerminalAsync(Profile, token, Temporary, SelectedRoute) : _sessions.OpenTerminalAsync(Profile.Id, token));
            SaveTemporary.IsVisible = Temporary;
            if (result.Succeeded)
                _session = result.Value;
            token.ThrowIfCancellationRequested();
            if (!result.Succeeded)
            {
                DisplayFailure(result.Error!);
                return;
            }
            var channel = await _sessions.GetChannelAsync(result.Value, token);
            if (!channel.Succeeded)
            {
                await ReleaseConnectionAsync();
                DisplayFailure(channel.Error!);
                return;
            }
            token.ThrowIfCancellationRequested();
            var snapshot = await _sessions.GetSnapshotAsync(result.Value, token);
            token.ThrowIfCancellationRequested();
            _route = snapshot.Value?.Route;
            SftpButton.IsVisible = !Temporary && _route is not null;
            ConnectionDetailsPanel.IsVisible = true;
            await RefreshInspectorAsync();
            token.ThrowIfCancellationRequested();
            Attach(channel.Value!, token);
            SplitButton.IsVisible = true;
            Status("Connected");
            OpenStateChanged?.Invoke(WorkspaceOpenState.Ready);
            if (Forwards is not null && _lastSession is { } old && _session is { } active && old != active)
            {
                var restored = await Forwards.RestoreSessionRulesAsync(old, active, token);
                if (!restored.Succeeded) ConnectionStatus.Text = restored.Error!.Summary;
            }
            _lastSession = _session;
            _confirmDisconnect = false;
            DisconnectButton.Content = TextFor("Disconnect");
        }
        catch (OperationCanceledException)
        {
            await ReleaseConnectionAsync();
            SetDisconnected();
        }
        finally { _operations.Release(); }
    }

    private void DisplayFailure(SshError error)
    {
        ReportFailure?.Invoke(error);
        _challenge = error.HostKey;
        OpenStateChanged?.Invoke(_challenge is null ? WorkspaceOpenState.Disconnected : WorkspaceOpenState.WaitingForInput);
        ReconnectButton.IsVisible = true;
        DisconnectButton.IsVisible = false;
        ConnectionStatus.Text = $"{TextFor("ConnectFailed")} · {error.Summary}";
        if (_challenge is null)
            return;
        (TrustHeading.Text, TrustDescription.Text) = HostKeyPrompt.Describe(_challenge);
        TrustPanel.IsVisible = true;
    }

    internal async Task<bool> AskFingerprintAsync(HostKeyObservation observation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _fingerprintDecision = decision;
        OpenStateChanged?.Invoke(WorkspaceOpenState.WaitingForInput);
        (TrustHeading.Text, TrustDescription.Text) = HostKeyPrompt.Describe(observation);
        TrustPanel.IsVisible = true;
        try { return await decision.Task.WaitAsync(token); }
        finally { _fingerprintDecision = null; TrustPanel.IsVisible = false; OpenStateChanged?.Invoke(WorkspaceOpenState.Opening); }
    }

    private async void CancelTrust(object? sender, RoutedEventArgs e)
    {
        if (_fingerprintDecision is { } pending) pending.TrySetResult(false);
        else await DisconnectAsync();
    }

    private async void Confirm(object? sender, RoutedEventArgs e)
    {
        if (_fingerprintDecision is { } pending) { pending.TrySetResult(true); return; }
        if (_challenge is not { } observation || _attempt is null || _closed)
            return;
        var token = _attempt.Token;
        _challenge = null;
        TrustPanel.IsVisible = false;
        ReconnectButton.IsVisible = false;
        try
        {
            var saved = await _sessions.ConfirmHostKeyAsync(observation, token);
            if (token.IsCancellationRequested)
                return;
            if (saved.Succeeded)
                await ConnectAsync();
            else
                DisplayFailure(saved.Error!);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void Attach(ITerminalChannel channel, CancellationToken token)
    {
        var effective = channel.Settings;
        var light = effective.Theme.Value == "Light";
        var foreground = light ? Color.Parse("#131D2C") : Colors.White;
        var background = light ? Colors.White : Color.Parse("#131D2C");
        var terminal = new RemoteTerminal(channel, token);
        var screen = new TerminalControl
        {
            AllowDirectInput = true, Foreground = new SolidColorBrush(foreground), Background = new SolidColorBrush(background),
            TerminalFontFamily = TerminalFont.Resolve(effective.FontFamily.Value), TerminalFontSize = effective.FontSize.Value,
            ScrollbackLines = effective.ScrollbackLines.Value
        };
        screen.AddHandler(Avalonia.Input.InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left && CopySelectionEnabled?.Invoke() == true
                && TerminalControl.CopyCommand.CanExecute(screen))
                TerminalControl.CopyCommand.Execute(screen);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        var copy = new MenuItem { Header = TextFor("CopyClipboard"), Command = TerminalControl.CopyCommand, CommandParameter = screen };
        var snippet = new MenuItem { Header = TextFor("SaveSelection") };
        var menu = new ContextMenu { ItemsSource = new[] { copy, snippet } };
        menu.Opening += (_, _) => snippet.IsEnabled = TerminalControl.CopyCommand.CanExecute(screen);
        snippet.Click += async (_, _) =>
        {
            if (!TerminalControl.CopyCommand.CanExecute(screen) || TopLevel.GetTopLevel(screen)?.Clipboard is not { } clipboard) return;
            var previous = await clipboard.TryGetInProcessDataAsync();
            TerminalControl.CopyCommand.Execute(screen);
            for (var attempt = 0; attempt < 20 && !token.IsCancellationRequested; attempt++)
            {
                var current = await clipboard.TryGetInProcessDataAsync();
                if (current is not null && !ReferenceEquals(previous, current))
                {
                    var selection = await current.TryGetTextAsync();
                    if (!string.IsNullOrEmpty(selection)) SnippetRequested?.Invoke(this, selection);
                    return;
                }
                await Task.Delay(20);
            }
            ConnectionStatus.Text = TextFor("SelectionUnavailable");
        };
        screen.ContextMenu = menu;
        var frame = new Border
        {
            Child = screen, Background = screen.Background,
            BorderThickness = new Avalonia.Thickness(1), Padding = new Avalonia.Thickness(11, 7)
        };
        void Ended(SshError? error) => EndChannel(channel.Id, error);
        var pane = new Pane(channel, terminal, screen, frame, Ended);
        _panes.Add(pane);
        terminal.Ended += Ended;
        screen.GotFocus += (_, _) => Activate(pane);
        Panes.Children.Add(frame);
        screen.CurrentSession = terminal;
        Activate(pane);
        FocusActivePane();
        ClosePaneButton.IsVisible = _panes.Count > 1;
    }

    private void Activate(Pane pane)
    {
        if (_active is not null) _active.Frame.BorderBrush = Brushes.Transparent;
        _active = pane;
        pane.Frame.BorderBrush = Brush.Parse("#669BCC");
        RefreshChannelInfo();
    }

    internal void RefreshChannelInfo()
    {
        if (_active is not { Channel.Settings: var settings } pane) return;
        EncodingValue.Text = settings.Encoding.Value;
        FontValue.Text = new Typeface(pane.Screen.TerminalFontFamily).GlyphTypeface.FamilyName;
        SizeValue.Text = settings.FontSize.Value.ToString();
        ChannelSettingsDetails.ItemsSource = new[]
        {
            Describe("TerminalEncoding", settings.Encoding), Describe("TerminalFont", settings.FontFamily),
            Describe("FontSize", settings.FontSize), Describe("TerminalTheme", settings.Theme, TextFor(settings.Theme.Value)),
            Describe("Scrollback", settings.ScrollbackLines)
        };
    }

    private static TerminalSettingRow Describe<T>(string label, TerminalSetting<T> setting, string? display = null) =>
        new(TextFor(label), display ?? setting.Value?.ToString(), TextFor("TerminalSource" + setting.Source));

    private async void Split(object? sender, RoutedEventArgs e)
    {
        if (_session is not { } session || _attempt is null || !await _operations.WaitAsync(0)) return;
        try
        {
            var token = _attempt.Token;
            var result = await _sessions.OpenSplitAsync(session, Profile.TerminalProfile?.InitialSize ?? new TerminalSize(80, 24), token);
            if (token.IsCancellationRequested) return;
            if (result.Succeeded) Attach(result.Value!, token);
            else ConnectionStatus.Text = result.Error!.Summary;
        }
        finally { _operations.Release(); }
    }

    private void ClosePane(object? sender, RoutedEventArgs e)
    {
        if (_panes.Count > 1 && _active is { } pane) EndChannel(pane.Channel.Id, null);
    }

    private async void EndChannel(TerminalChannelId id, SshError? error)
    {
        await _operations.WaitAsync();
        try
        {
            if (_session is not { } session || _panes.FirstOrDefault(pane => pane.Channel.Id == id) is not { } pane) return;
            Detach(pane);
            await _sessions.CloseChannelAsync(session, id, CancellationToken.None);
            await pane.Terminal.DrainAsync();
            if (_panes.Count == 0)
            {
                _session = null;
                await ReleaseConnectionAsync();
                SetDisconnected();
                if (error is not null && !_closed) DisplayFailure(error);
            }
            else if (_active is null)
            {
                Activate(_panes[^1]);
                FocusActivePane();
            }
        }
        finally { _operations.Release(); }
    }

    private void Detach(Pane pane)
    {
        pane.Terminal.Ended -= pane.Ended;
        pane.Screen.CurrentSession = null;
        pane.Terminal.Dispose();
        Panes.Children.Remove(pane.Frame);
        pane.Screen.Dispose();
        _panes.Remove(pane);
        if (_active == pane) _active = null;
        ClosePaneButton.IsVisible = _panes.Count > 1;
    }

    private void SaveTemp(object? sender, RoutedEventArgs e) => SaveRequested?.Invoke(Profile);
    internal event Action<TerminalTab>? RulesRequested;
    private void OpenRules(object? sender, RoutedEventArgs e) => RulesRequested?.Invoke(this);
    private async void Details(object? sender, RoutedEventArgs e) => await RefreshInspectorAsync();

    internal async Task RefreshInspectorAsync()
    {
        if (_session is not { } id) return;
        try
        {
            var snapshot = await _sessions.GetSnapshotAsync(id, _windowToken);
            var rules = Forwards is null ? null : (await Forwards.ListRuntimeStatusAsync(_windowToken)).Value;
            if (_session != id || snapshot.Value is not { Route: { } route } s) return;
            var hops = (route.Proxy is null ? Array.Empty<string>() : new[] { route.Proxy.Name })
                .Concat(route.JumpHosts.Select(h => h.Endpoint.Host.Value)).Append(route.Target.Host.Value);
            RouteInfo.Text = string.Join(" → ", hops.Prepend(TextFor("Machine")));
            var active = rules?.Where(r => r.SessionId == id && r.State == Core.PortForwarding.PortForwardState.Running)
                .Select(r => r.ActiveProfile?.Name ?? r.PortForwardProfileId.ToString()).ToArray();
            ForwardSummary.Text = active is { Length: > 0 } ? string.Join(Environment.NewLine, active) : TextFor("NoActiveForwards");
            EncryptionValue.Text = s.Encryption ?? "—";
            ExchangeValue.Text = s.KeyExchange ?? "—";
            FingerprintValue.Text = s.ServerFingerprint ?? "—";
            var elapsed = DateTimeOffset.UtcNow - s.StartedAt;
            ElapsedValue.Text = elapsed is { } duration
                ? duration.ToString(duration.TotalDays >= 1 ? @"d\.hh\:mm\:ss" : @"hh\:mm\:ss")
                : "—";
        }
        catch (OperationCanceledException) when (_windowToken.IsCancellationRequested) { }
    }

    private async void Retry(object? sender, RoutedEventArgs e) => await ConnectAsync();
    private async void Disconnect(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!_confirmDisconnect && _session is { } id && Forwards is not null)
            {
                var rows = await Forwards.ListRuntimeStatusAsync(_windowToken);
                var count = rows.Value?.Count(r => r.SessionId == id && r.State == Core.PortForwarding.PortForwardState.Running) ?? 0;
                if (count > 0)
                {
                    ConnectionStatus.Text = string.Format(TextFor("DisconnectUsers"), count);
                    DisconnectButton.Content = TextFor("ConfirmDisconnect"); _confirmDisconnect = true; return;
                }
            }
            await DisconnectAsync();
        }
        catch (OperationCanceledException) when (_windowToken.IsCancellationRequested) { }
    }

    public async Task CloseAsync()
    {
        _closed = true;
        ClosingTab?.Invoke();
        await DisconnectAsync(releaseChannelsOnly: true);
        Removed?.Invoke(this);
    }

    private async Task DisconnectAsync(bool releaseChannelsOnly = false)
    {
        _disconnectVersion++;
        _attempt?.Cancel();
        await _operations.WaitAsync();
        try
        {
            await ReleaseConnectionAsync(releaseChannelsOnly);
            SetDisconnected();
        }
        finally { _operations.Release(); }
    }

    private void SetDisconnected()
    {
        OpenStateChanged?.Invoke(WorkspaceOpenState.Disconnected);
        Status("Disconnected");
        TrustPanel.IsVisible = DisconnectButton.IsVisible = false;
        ReconnectButton.IsVisible = true;
        _challenge = null;
    }

    private async Task ReleaseConnectionAsync(bool releaseChannelsOnly = false)
    {
        RouteInfo.Text = ForwardSummary.Text = ElapsedValue.Text = EncodingValue.Text = FontValue.Text = SizeValue.Text = "—";
        EncryptionValue.Text = ExchangeValue.Text = FingerprintValue.Text = null;
        ChannelSettingsDetails.ItemsSource = null;
        ConnectionDetailsPanel.IsExpanded = false;
        _route = null;
        ConnectionDetailsPanel.IsVisible = SplitButton.IsVisible = SftpButton.IsVisible = false;
        _attempt?.Cancel();
        var panes = _panes.ToArray();
        foreach (var pane in panes) Detach(pane);
        if (_session is { } session)
        {
            if (releaseChannelsOnly && panes.Length > 0)
            {
                foreach (var pane in panes) await _sessions.CloseChannelAsync(session, pane.Channel.Id, CancellationToken.None);
            }
            else await _sessions.CloseAsync(session, CancellationToken.None);
            _session = null;
        }
        await Task.WhenAll(panes.Select(pane => pane.Terminal.DrainAsync()));
        _attempt?.Dispose();
        _attempt = null;
    }
}
