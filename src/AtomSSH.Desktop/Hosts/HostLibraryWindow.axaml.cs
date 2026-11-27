using CheckBox = AtomUI.Desktop.Controls.CheckBox;
using System.ComponentModel;
using System.Globalization;
using AtomSSH.Application.Sessions;
using AtomSSH.Application.Sftp;
using AtomSSH.Core.Network;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.Ports;
using AtomSSH.Desktop.Sftp;
using AtomSSH.Application.Transfers;
using AtomSSH.Application.Settings;
using AtomSSH.Core.Transfers;
using AtomSSH.Desktop.Terminal;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using NavMenuNode = AtomUI.Desktop.Controls.NavMenuNode;
using NavMenuItemClickEventArgs = AtomUI.Desktop.Controls.NavMenuItemClickEventArgs;
using AtomWindow = AtomUI.Desktop.Controls.Window;
using AtomToolTip = AtomUI.Desktop.Controls.ToolTip;
using WindowMessageManager = AtomUI.Desktop.Controls.WindowMessageManager;
using NotificationPosition = AtomUI.Desktop.Controls.NotificationPosition;
using MessageType = AtomUI.Desktop.Controls.MessageType;

namespace AtomSSH.Desktop.Hosts;

public partial class HostLibraryWindow : AtomWindow
{
    public static FuncValueConverter<Control, AtomToolTip?> SidebarTip { get; } =
        new(anchor => anchor is null ? null : new AtomToolTip
        {
            Content = new AtomUI.Desktop.Controls.TextBlock
            {
                [!TextBlock.TextProperty] = anchor[!AutomationProperties.NameProperty],
                FontSize = 12,
                TextWrapping = Avalonia.Media.TextWrapping.NoWrap
            }
        });

    private HostLibraryViewModel _library = null!;
    private SessionAppService _sessions = null!;
    private WorkspaceOpenService _openRequests = null!;
    private SftpAppService _sftp = null!;
    private readonly SftpDirectoryHistory _directoryHistory = new();
    private TransferAppService _transfers = null!;
    private SettingsAppService _settings = null!;
    internal IVaultAccess VaultAccess { get; set; } = null!;
    internal Func<bool>? CopySelectionEnabled { get; set; }
    private AtomSSH.Application.Monitoring.MonitorAppService _monitor = null!;
    private bool _confirmedClose;
    private bool _checkingClose;
    private TaskCompletionSource<bool>? _identityDecision;
    private readonly Dictionary<Guid, AtomUI.Desktop.Controls.Button> _tabs = [];
    private IEnumerable<Control> TabViews => _tabs.Values.Select(header => (Control)header.Tag!);
    private CancellationToken _windowToken;
    private SshProfile? _selected;
    private bool _detailsOpenedFromCard;
    private bool _passwordFromHost;
    internal AtomSSH.Application.Network.NetworkInventoryAppService NetworkInventory { get; set; } = null!;
    private ProxyCatalog _catalog = new();
    private readonly Dictionary<SshProfileId, EndpointObservation> _probes = [];
    internal Func<TransferTaskId, TransferStatus?>? TransferStatusFor { get; set; }
    private AtomSSH.Application.PortForwarding.PortForwardAppService _forwards = null!;
    private AtomSSH.Application.Network.ProxyAppService _proxies = null!;
    private SshProfileId? _copySource;
    private bool _quick;
    private SshProfileGroup[] _groups = [];
    private bool _busy;

    public HostLibraryWindow()
    {
        InitializeComponent();
        Drawer.AddHandler(PointerPressedEvent, OnDrawerPointerPressed, RoutingStrategies.Tunnel);
        Opened += (_, _) => Messages ??= new WindowMessageManager(this) { Position = NotificationPosition.TopCenter, MaxItems = 2 };
        Closed += (_, _) => { Messages?.Dispose(); Messages = null; };
        CurrentTerminal.PropertyChanged += (_, change) =>
        {
            if (change.Property != ContentControl.ContentProperty) return;
            ReleaseRuleSidebar();
            SyncWorkspace();
            if (CurrentTerminal.Content is TerminalTab tab)
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (CurrentTerminal.Content == tab) tab.FocusActivePane();
                }, Avalonia.Threading.DispatcherPriority.Loaded);
        };
        AddHandler(Avalonia.Input.InputElement.KeyDownEvent, WorkspaceShortcut, RoutingStrategies.Tunnel);
        // City observes native close after this guard has had a chance to veto it.
        Closing += CheckClose;
    }

    internal WindowMessageManager? Messages { get; private set; }

    internal void BindLibrary(HostLibraryViewModel library, SessionAppService sessions, WorkspaceOpenService openRequests, SftpAppService sftp,
        TransferAppService transfers, SettingsAppService settings, AtomSSH.Application.PortForwarding.PortForwardAppService forwards, AtomSSH.Application.Network.ProxyAppService proxies, AtomSSH.Application.Monitoring.MonitorAppService monitor, IHostKeyReview identity, CancellationToken windowToken)
    {
        _library = library;
        GroupFilter.SelectionChanged += (_, _) =>
        {
            var group = (GroupFilter.SelectedItem as GroupChoice)?.Group;
            GroupFilterCaption.Text = group?.Name ?? TextFor("AllGroups");
            library.FilterGroup(group);
        };
        _sessions = sessions;
        _openRequests = openRequests;
        _sftp = sftp;
        _transfers = transfers;
        _settings = settings;
        TransferQueue.Bind(transfers, library, identity, windowToken);
        TransferPreferences.Bind(settings, windowToken);
        TransferPreferences.LimitChanged += TransferQueue.ApplyLimit;
        TransferPreferences.LanguageChanged += () =>
        {
            foreach (var tab in TabViews.OfType<TerminalTab>()) tab.RefreshChannelInfo();
            RefreshHostFilters();
            RefreshGroupChoices();
            WorkspaceStatus.Text = string.Format(TextFor("OpenTabCount"), _tabs.Count);
            if (TransferPreferences.IsVisible) StatusText.Text = TextFor("Settings");
        };
        TransferQueue.SummaryChanged += summary => TransferStatusText.Text = summary;
        _windowToken = windowToken;
        _monitor = monitor;
        MonitorDashboard.Identity = identity;
        MonitorDashboard.Bind(monitor, library, windowToken);
        Opened += async (_, _) =>
        {
            try
            {
                var loaded = await monitor.LoadAsync(windowToken);
                if (!loaded.Succeeded) StatusText.Text = loaded.Error!.Summary;
                var preferences = await settings.GetAsync(windowToken);
                if (preferences.Value is { } current) TransferQueue.ApplyLimit(current.MaxConcurrentTransfers);
                TransferQueue.NotifyChange();
            }
            catch (OperationCanceledException) when (windowToken.IsCancellationRequested) { }
        };
        _proxies = proxies;
        NetworkRoutes.TerminalRequested += async (profile, route) => { _selected = profile; await OpenTerminalAsync(true, selectedRoute: route); };
        NetworkRoutes.Bind(proxies, library, identity, windowToken);
        _forwards = forwards; Forwarding.Identity = identity; Forwarding.Sessions = sessions;
        Forwarding.Bind(forwards, library, windowToken, async profile =>
            {
                _selected = profile;
                return (await OpenTerminalAsync(true))?.SessionId;
            });
        Opened += async (_, _) => await Forwarding.AutoStartAsync();
        library.ProbeSummary = id => _probes.TryGetValue(id, out var sample)
            ? $"{TextFor(sample.Error is null ? "ProbeOk" : "ProbeFailed")} · {TextFor(sample.Stage)} · {sample.MeasuredAt.LocalDateTime:t}"
            : string.Empty;
        RefreshHostFilters();
        SelectSidebarItem("NavHosts");
        WorkspaceStatus.Text = string.Format(TextFor("OpenTabCount"), _tabs.Count);
        SizeChanged += (_, _) => ArrangeWorkspace();
        DataContext = library;
        library.PropertyChanged += OnLibraryChanged;
        Opened += async (_, _) => await LoadLibraryAsync();
        Closed += (_, _) => library.PropertyChanged -= OnLibraryChanged;
    }

    private void RefreshHostFilters()
    {
        int probe = Math.Max(0, ProbeFilter.SelectedIndex), route = Math.Max(0, RouteFilter.SelectedIndex);
        ProbeFilter.ItemsSource = new[] { TextFor("AllProbes"), TextFor("ProbeOk"), TextFor("ProbeFailed"), TextFor("NotProbed") };
        RouteFilter.ItemsSource = new[] { TextFor("AllHostRoutes"), TextFor("ExplicitJump"), TextFor("ExplicitProxy") };
        ProbeFilter.SelectedIndex = probe;
        RouteFilter.SelectedIndex = route;
    }

    private string TextFor(string key) => (string)Avalonia.Application.Current!.Resources[key]!;

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e) => UpdateCounts();

    private void UpdateCounts()
    {
        EmptyHosts.IsVisible = _library.VisibleHosts.Count == 0;
        if (!LibraryPane.IsVisible && !KeychainPane.IsVisible) return;
        StatusText.Text = KeychainPane.IsVisible
            ? $"{TextFor("Keychain")} · {_library.Credentials.Count}"
            : $"{TextFor("Hosts")} · {_library.VisibleHosts.Count}";
    }

    private async void Reload(object? sender, RoutedEventArgs e) => await LoadLibraryAsync();

    private Task LoadLibraryAsync() => RunAsync(async () =>
    {
        var loaded = await _library.LoadAsync(_windowToken);
        RetryButton.IsVisible = !loaded.Succeeded;
        if (loaded.Succeeded)
        {
            var proxies = await _proxies.ReadAsync(_windowToken);
            if (proxies.Value is { } catalog) _catalog = catalog;
            await ReloadGroupsAsync();
            UpdateCounts();
        }
        else
            StatusText.Text = TextFor("LoadError");
    });

    private async Task<bool> ReloadGroupsAsync(Guid? selectedGroupId = null)
    {
        var result = await _library.GroupsAsync(_windowToken);
        if (!result.Succeeded) { StatusText.Text = result.Error!.Summary; return false; }
        RefreshGroupChoices(result.Value!.ToArray(), selectedGroupId);
        return true;
    }

    private void RefreshGroupChoices(SshProfileGroup[]? groups = null, Guid? selectedGroupId = null)
    {
        var previousId = selectedGroupId ?? (GroupFilter.SelectedItem as GroupChoice)?.Group?.Id;
        var editorGroup = _groups.ElementAtOrDefault(HostGroup.SelectedIndex - 1)?.Id;
        var batchGroup = _groups.ElementAtOrDefault(BatchGroup.SelectedIndex - 1)?.Id;
        if (groups is not null) _groups = groups;
        GroupChoice[] choices = [new(TextFor("AllGroups"), null), .. _groups.Select(group => new GroupChoice(group.Name, group))];
        GroupFilter.ItemsSource = choices;
        GroupFilter.SelectedItem = choices.FirstOrDefault(choice => choice.Group?.Id == previousId) ?? choices[0];
        var names = new[] { TextFor("Ungrouped") }.Concat(_groups.Select(g => g.Name)).ToArray();
        HostGroup.ItemsSource = names;
        HostGroup.SelectedIndex = Array.FindIndex(_groups, g => g.Id == editorGroup) + 1;
        BatchGroup.ItemsSource = names;
        BatchGroup.SelectedIndex = Array.FindIndex(_groups, g => g.Id == batchGroup) + 1;
    }
    private void FilterHosts(object? sender, SelectionChangedEventArgs e) => ApplyHostFilters();
    private void ApplyHostFilters()
    {
        if (_library is null) return;
        _library.FilterStatus(host =>
        {
            var probe = _probes.GetValueOrDefault(host.Id);
            var matches = ProbeFilter.SelectedIndex switch
            {
                1 => probe is { Error: null },
                2 => probe?.Error is not null,
                3 => probe is null,
                _ => true
            };
            return matches && (RouteFilter.SelectedIndex switch
            {
                1 => host.JumpHostProfileId.HasValue,
                2 => _catalog.HostBindings.ContainsKey(host.Id.Value),
                _ => true
            });
        });
    }
    private void ClearFilters(object? sender, RoutedEventArgs e)
    {
        _library.Search = "";
        GroupFilter.SelectedIndex = 0;
        RouteFilter.SelectedIndex = ProbeFilter.SelectedIndex = 0;
    }
    private async void ShowHosts(object? sender, RoutedEventArgs e) => await ShowHostsAsync();
    private async void ShowKeychain(object? sender, RoutedEventArgs e)
    {
        if (await NavigateAsync(WorkspaceRoutes.Keychain(), Vault.LoadEntriesAsync)) UpdateCounts();
    }

    private void ShowHostActions(object? sender, RoutedEventArgs e) => HostActionsMenu.Open(MoreHostButton);
    private void DismissDrawer(object? sender, RoutedEventArgs e) => SetDrawer(null);
    private async void CardTerminal(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not HostLibraryViewModel.HostCard card) return;
        _selected = card.Host;
        await OpenTerminalAsync(false);
    }
    private async void CardSftp(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not HostLibraryViewModel.HostCard card) return;
        _selected = card.Host;
        await OpenSftpAsync(card.Host, null, false);
    }

    private void ArrangeWorkspace()
    {
        WorkspaceBody.RowDefinitions[1].Height = QueueDock.IsVisible
            ? new GridLength((ClientSize.Height < 600 ? 123 : Math.Clamp(ClientSize.Height * .29, 155, 255)))
            : new GridLength(0);
    }

    private void SyncWorkspace()
    {
        bool dock = Workbench.IsVisible && CurrentTerminal.Content is SftpTab;
        if (dock && QueueDock.Child is null)
        {
            QueuePage.Child = null;
            QueueDock.Child = TransferQueue;
        }
        else if (!dock && QueueDock.Child is not null)
        {
            QueueDock.Child = null;
            QueuePage.Child = TransferQueue;
        }
        QueueDock.IsVisible = dock;
        TransferQueue.IsVisible = dock || QueuePage.IsVisible;
        if (dock) TransferQueue.NotifyChange();
        foreach (var button in _tabs.Values) button.Classes.Set("active", button.Tag == CurrentTerminal.Content);
        WorkspaceStatus.Text = string.Format(TextFor("OpenTabCount"), _tabs.Count);
        SessionForwardsButton.IsVisible = SessionRulesSite.IsVisible;
        ArrangeWorkspace();
    }
    private void ReleaseRuleSidebar()
    {
        if (SessionRulesSite.Child is null) return;
        SessionRulesSite.IsVisible = SessionForwardsButton.IsVisible = false;
        foreach (var terminal in TabViews.OfType<TerminalTab>()) terminal.Inspector.IsVisible = true;
        SessionRulesSite.Child = null;
        Forwarding.IsVisible = false;
        ForwardPage.Child = Forwarding;
        if (CurrentTerminal.Content is TerminalTab tab) _ = tab.RefreshInspectorAsync();
    }

    private void SidebarItemClick(object? sender, NavMenuItemClickEventArgs e)
    {
        switch (e.NavMenuItem.ItemKey?.Value)
        {
            case "Workbench": ShowWorkbench(sender, e); break;
            case "NavHosts": ShowHosts(sender, e); break;
            case "Monitoring": ShowMonitoring(sender, e); break;
            case "Keychain": ShowKeychain(sender, e); break;
            case "NavProxy": ShowNetwork(sender, e); break;
            case "Forwards": ShowForwards(sender, e); break;
            case "Settings": ShowSettings(sender, e); break;
        }
    }

    private void ToggleSidebar(object? sender, RoutedEventArgs e) =>
        MainNavigation.IsInlineCollapsed = !MainNavigation.IsInlineCollapsed;

    private void SelectSidebarItem(string key) =>
        MainNavigation.SelectedItem = MainNavigation.Items.OfType<NavMenuNode>().Single(node => node.ItemKey?.Value == key);

    private async void ShowImport(object? sender, RoutedEventArgs e)
    {
        if (await NavigateAsync(WorkspaceRoutes.Import())) ImportFiles.Open();
    }
    private void ShowSnippets(object? sender, RoutedEventArgs e) => OpenSnippets(CurrentTerminal.Content as TerminalTab, null);
    private async void OpenSnippets(TerminalTab? tab, string? selection)
    {
        await NavigateAsync(WorkspaceRoutes.Snippets(),
            () => SnippetLibrary.OpenAsync(TabViews.OfType<TerminalTab>(), tab?.ActiveChannel, selection));
    }
    private async void ShowMonitoring(object? sender, RoutedEventArgs e)
    {
        if (await NavigateAsync(WorkspaceRoutes.Monitoring())) MonitorDashboard.Open();
    }
    private async void ShowNetwork(object? sender, RoutedEventArgs e)
    {
        await NavigateAsync(WorkspaceRoutes.Network(), NetworkRoutes.OpenAsync);
    }

    private async void ShowForwards(object? sender, RoutedEventArgs e)
    {
        if (await NavigateAsync(WorkspaceRoutes.Forwards(), () => Forwarding.OpenAsync(null, null)))
            Forwarding.IsVisible = true;
    }
    private async void ShowSessionForwards(object? sender, RoutedEventArgs e)
    {
        if (CurrentTerminal.Content is not TerminalTab tab) return;
        if (SessionRulesSite.IsVisible) { ReleaseRuleSidebar(); return; }
        ForwardPage.Child = null;
        SessionRulesSite.Child = Forwarding;
        SessionRulesSite.Width = Math.Clamp(Bounds.Width * 0.43, 350, 600);
        tab.Inspector.IsVisible = false;
        SessionRulesSite.IsVisible = SessionForwardsButton.IsVisible = Forwarding.IsVisible = true;
        await Forwarding.OpenAsync(tab.Profile.Id, tab.SessionId);
    }

    private async Task<bool> ShowHostsAsync()
    {
        if (!await NavigateAsync(WorkspaceRoutes.Hosts())) return false;
        if (_selected is not null) DisplayHost(_selected);
        UpdateCounts();
        return true;
    }

    private async void WorkspaceShortcut(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (!Workbench.IsVisible || !MainPane.IsEnabled || _windowToken.IsCancellationRequested ||
            e.KeyModifiers != Avalonia.Input.KeyModifiers.Control) return;
        if (e.Key == Avalonia.Input.Key.T)
        {
            e.Handled = true;
            await ChooseNewTabAsync();
        }
        else if (e.Key == Avalonia.Input.Key.W && CurrentTerminal.Content is Control tab)
        {
            e.Handled = true;
            if (tab is TerminalTab terminal) await terminal.CloseAsync();
            else if (tab is SftpTab browser) await browser.CloseAsync();
        }
    }

    private async void NewWorkspaceTab(object? sender, RoutedEventArgs e) => await ChooseNewTabAsync();
    private async Task ChooseNewTabAsync()
    {
        var options = _library.AllHosts.ToArray();
        if (options.Length == 0) { if (await ShowHostsAsync()) QuickConnect(null, new RoutedEventArgs()); return; }
        var list = new ComboBox { ItemsSource = options.Select(h => $"{h.Name} · {h.UserName}@{h.Endpoint.Host.Value}:{h.Endpoint.Port}").ToArray(), SelectedIndex = 0 };
        var accept = new AtomUI.Desktop.Controls.Button { Content = TextFor("OpenTerminal") };
        var quick = new AtomUI.Desktop.Controls.Button { Content = TextFor("QuickConnect") };
        var cancel = new AtomUI.Desktop.Controls.Button { Content = TextFor("Cancel") };
        var dialog = new AtomWindow
        {
            Title = TextFor("PickConnectionHost"), Width = 430, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 8,
                Children = { list, new WrapPanel { Children = { accept, quick, cancel } } } }
        };
        accept.Click += (_, _) => dialog.Close(list.SelectedIndex);
        quick.Click += (_, _) => dialog.Close(-1);
        cancel.Click += (_, _) => dialog.Close();
        var choice = await dialog.ShowDialog<int?>(this);
        if (!choice.HasValue || _windowToken.IsCancellationRequested) return;
        if (choice == -1) { if (await ShowHostsAsync()) QuickConnect(null, new RoutedEventArgs()); return; }
        _selected = options[choice.Value];
        await OpenTerminalAsync(true);
    }
    private async void ShowWorkbench(object? sender, RoutedEventArgs e)
    {
        await NavigateAsync(WorkspaceRoutes.Workbench());
    }

    private async void ShowQueue(object? sender, RoutedEventArgs e)
    {
        await NavigateAsync(WorkspaceRoutes.Transfers(), TransferQueue.LoadPageAsync);
    }

    private async void ShowSettings(object? sender, RoutedEventArgs e)
    {
        await NavigateAsync(WorkspaceRoutes.Settings(), TransferPreferences.LoadAsync);
    }

    private async void CheckClose(object? sender, WindowClosingEventArgs e)
    {
        if (_confirmedClose || _transfers is null || e.CloseReason == WindowCloseReason.OSShutdown) return;
        e.Cancel = true;
        if (_checkingClose || ExitPanel.IsVisible) return;
        _checkingClose = true;
        try
        {
            var state = await _transfers.ListStateAsync(_windowToken);
            var running = state.Value?.Count(row => row.Status == TransferStatus.Running) ?? 0;
            var pending = state.Value?.Count(row => row.Status is TransferStatus.Pending or TransferStatus.Paused) ?? 0;
            if (state.Succeeded && running + pending == 0)
            {
                _confirmedClose = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(Close);
                return;
            }
            ExitMessage.Text = state.Succeeded
                ? string.Format(TextFor("ExitTransfers"), running, pending)
                : TextFor("LoadError");
            ExitPanel.IsVisible = true;
            MainPane.IsEnabled = false;
            KeepWorkingButton.Focus();
        }
        catch (OperationCanceledException) when (_windowToken.IsCancellationRequested) { }
        finally { _checkingClose = false; }
    }

    private void KeepWorking(object? sender, RoutedEventArgs e)
    {
        ExitPanel.IsVisible = false;
        MainPane.IsEnabled = !IdentityPanel.IsVisible;
    }

    private void ConfirmExit(object? sender, RoutedEventArgs e)
    {
        _confirmedClose = true;
        Close();
    }

    internal async Task<bool> AskFingerprintAsync(HostKeyObservation observation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        (IdentityHeading.Text, IdentityDetail.Text) = HostKeyPrompt.Describe(observation);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _identityDecision = completion;
        MainPane.IsEnabled = false;
        IdentityPanel.IsVisible = true;
        RejectIdentityButton.Focus();
        try { return await completion.Task.WaitAsync(token); }
        finally
        {
            _identityDecision = null;
            IdentityPanel.IsVisible = false;
            MainPane.IsEnabled = !ExitPanel.IsVisible;
        }
    }

    private void AcceptIdentity(object? sender, RoutedEventArgs e) => _identityDecision?.TrySetResult(true);
    private void RejectIdentity(object? sender, RoutedEventArgs e) => _identityDecision?.TrySetResult(false);

    private async void OpenTerminal(object? sender, RoutedEventArgs e) => await OpenTerminalAsync(false);
    private async void OpenIndependentTerminal(object? sender, RoutedEventArgs e) => await OpenTerminalAsync(true);

    private async Task<TerminalTab?> OpenTerminalAsync(bool independent, bool temporary = false, ConnectionRoute? selectedRoute = null)
    {
        if (_selected is not { } profile)
            return null;
        if (!await NavigateAsync(WorkspaceRoutes.Workbench())) return null;
        return await OpenTerminalTabAsync(profile, _openRequests.Open(profile.Id, WorkspacePurpose.Terminal, independent), temporary, selectedRoute);
    }

    private async Task<TerminalTab> OpenTerminalTabAsync(SshProfile profile, WorkspaceOpenRequest request, bool temporary = false, ConnectionRoute? selectedRoute = null)
    {
        if (request.Action != WorkspaceOpenAction.Create)
        {
            var existing = (TerminalTab)_tabs[request.TabId].Tag!;
            CurrentTerminal.Content = existing;
            if (request.Action == WorkspaceOpenAction.Reconnect) await existing.ConnectAsync();
            return existing;
        }
        var tab = new TerminalTab(_sessions, profile, _windowToken) { SelectedRoute = selectedRoute, Forwards = _forwards, Temporary = temporary, CopySelectionEnabled = CopySelectionEnabled, ReportFailure = error => _monitor.RecordUserFailure(profile.Id, error) };
        AddTab(request.TabId, tab, profile.Name);
        tab.RulesRequested += source => { if (CurrentTerminal.Content == source) ShowSessionForwards(null, new RoutedEventArgs()); };
        tab.SnippetRequested += OpenSnippets;
        tab.SaveRequested += async draft => { if (await ShowHostsAsync()) BeginEdit(draft); };
        tab.Removed += closed => RemoveTab(request.TabId, closed);
        tab.SftpRequested += OpenTerminalSftp;
        await tab.ConnectAsync();
        return tab;
    }

    private async void OpenHostSftp(object? sender, RoutedEventArgs e)
    {
        if (_selected is { } profile) await OpenSftpAsync(profile, null, false);
    }

    private async void OpenIndependentSftp(object? sender, RoutedEventArgs e)
    {
        if (_selected is { } profile) await OpenSftpAsync(profile, null, true);
    }

    private async void OpenTerminalSftp(TerminalTab source, ConnectionRoute route) =>
        await OpenSftpAsync(source.Profile, route, false);

    private async Task OpenSftpAsync(SshProfile profile, ConnectionRoute? route, bool independent)
    {
        if (!await NavigateAsync(WorkspaceRoutes.Workbench())) return;
        var request = _openRequests.Open(profile.Id, WorkspacePurpose.Sftp, independent);
        if (request.Action != WorkspaceOpenAction.Create)
        {
            var existing = (SftpTab)_tabs[request.TabId].Tag!;
            CurrentTerminal.Content = existing;
            if (request.Action == WorkspaceOpenAction.Reconnect) await existing.OpenAsync();
            return;
        }
        var tab = new SftpTab(_sftp, _sessions, _transfers, _settings, _library, profile, route, _directoryHistory, _windowToken);
        AddTab(request.TabId, tab, $"SFTP · {profile.Name}");
        tab.Removed += closed => RemoveTab(request.TabId, closed);
        await tab.OpenAsync();
    }

    private void AddTab(Guid tabId, Control tab, string title)
    {
        var caption = new TextBlock { Text = title, MaxWidth = 220, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        AtomToolTip.SetTip(caption, title);
        var status = new TextBlock { Name = "TabStatus", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        IDisposable? statusBinding = null;
        void UpdateState(WorkspaceOpenState state)
        {
            _openRequests.Update(tabId, state);
            statusBinding?.Dispose();
            var key = state switch
            {
                WorkspaceOpenState.Opening => "TabConnecting",
                WorkspaceOpenState.WaitingForInput => "TabNeedsInput",
                WorkspaceOpenState.Disconnected => "TabDisconnected",
                _ => null
            };
            status.IsVisible = key is not null;
            statusBinding = key is null ? null : status.Bind(TextBlock.TextProperty, this.GetResourceObservable(key));
        }
        void Closing()
        {
            statusBinding?.Dispose();
            _openRequests.Close(tabId);
            if (tab is TerminalTab terminal) terminal.OpenStateChanged = null;
            else if (tab is SftpTab files) files.OpenStateChanged = null;
        }
        if (tab is TerminalTab terminal)
        {
            terminal.OpenStateChanged = UpdateState;
            terminal.ClosingTab = Closing;
        }
        else if (tab is SftpTab files)
        {
            files.OpenStateChanged = UpdateState;
            files.ClosingTab = Closing;
        }
        UpdateState(WorkspaceOpenState.Opening);
        var close = new AtomUI.Desktop.Controls.Button
        {
            Content = new AtomUI.Icons.AntDesign.CloseOutlined { Width = 10, Height = 10 },
            ButtonType = AtomUI.Desktop.Controls.ButtonType.Text, Width = 22, Height = 22,
            Padding = new Avalonia.Thickness(0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        AtomToolTip.SetTip(close, TextFor("CloseTab"));
        Avalonia.Automation.AutomationProperties.SetName(close, TextFor("CloseTab") + " · " + title);
        close.Click += async (_, e) =>
        {
            e.Handled = true;
            if (tab is TerminalTab terminal) await terminal.CloseAsync();
            else if (tab is SftpTab files) await files.CloseAsync();
        };
        var button = new AtomUI.Desktop.Controls.Button
        {
            Tag = tab, ButtonType = AtomUI.Desktop.Controls.ButtonType.Text, Height = 30,
            Padding = new Avalonia.Thickness(9, 0, 3, 0),
            Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = { caption, status, close } }
        };
        button.Click += (_, _) => CurrentTerminal.Content = tab;
        _tabs.Add(tabId, button);
        TerminalTabs.Children.Add(button);
        CurrentTerminal.Content = tab;
        EmptyWorkspace.IsVisible = false;
    }

    private void RemoveTab(Guid tabId, Control tab)
    {
        if (_tabs.Remove(tabId, out var button))
            TerminalTabs.Children.Remove(button);
        if (tab is TerminalTab terminal)
        {
            terminal.SftpRequested -= OpenTerminalSftp;
        }
        if (tab is SftpTab sftp)
        {
            var count = sftp.SubmittedTasks.Count(id => TransferStatusFor?.Invoke(id) is TransferStatus.Pending or TransferStatus.Running or TransferStatus.Paused);
            if (count > 0)
            {
                StatusText.Text = string.Format(TextFor("BackgroundTasks"), count);
                BackgroundQueue.IsVisible = true;
            }
        }
        if (CurrentTerminal.Content == tab)
            CurrentTerminal.Content = TabViews.LastOrDefault();
        EmptyWorkspace.IsVisible = _tabs.Count == 0;
        WorkspaceStatus.Text = string.Format(TextFor("OpenTabCount"), _tabs.Count);
    }

    internal Task WindowCleanup { get; set; } = Task.CompletedTask;
    internal async Task CloseWorkspaceAsync()
    {
        try
        {
            await Task.WhenAll(TabViews.ToArray().Select(tab =>
                tab is TerminalTab terminal ? terminal.CloseAsync() : ((SftpTab)tab).CloseAsync()));
        }
        finally
        {
            await _windowSession.CloseAsync();
            foreach (var page in _pages.Values) await page.Model.DisposeAsync();
        }
    }

    private void SetDrawer(Control? panel)
    {
        _detailsOpenedFromCard = false;
        Batch.IsVisible = panel == Batch;
        Details.IsVisible = panel == Details;
        HostForm.IsVisible = panel == HostForm;
        PasswordForm.IsVisible = panel == PasswordForm;
        Drawer.IsVisible = panel is not null;
        DrawerScroll.ScrollToHome();
        DetailDeleteFeedback.IsVisible = false;
        _library?.Highlight(panel == Details ? _selected?.Id : null);
        ArrangeWorkspace();
        FormError.IsVisible = false;
    }

    private SshProfile[] _reviewedHosts = [];
    private SshProfileId? _confirmedDelete;
    private void OpenBatch(object? sender, RoutedEventArgs e)
    {
        _reviewedHosts = [];
        SetDrawer(Batch); BatchHosts.Children.Clear(); ConfirmBatch.IsVisible = false; BatchFeedback.Text = null; AllBatch.IsChecked = false;
        BatchGroup.ItemsSource = new[] { TextFor("Ungrouped") }.Concat(_groups.Select(g => g.Name)).ToArray(); BatchGroup.SelectedIndex = 0;
        foreach (var host in _library.VisibleHosts)
        {
            var toggle = new CheckBox { Content = host.Name, Tag = host };
            toggle.IsCheckedChanged += (_, _) =>
            {
                _reviewedHosts = [];
                ConfirmBatch.IsVisible = false;
                BatchFeedback.Text = null;
            };
            BatchHosts.Children.Add(toggle);
        }
    }
    private SshProfile[] ChosenHosts() => BatchHosts.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (SshProfile)c.Tag!).ToArray();
    private void ToggleBatch(object? sender, RoutedEventArgs e)
    {
        if (BatchHosts is not null) foreach (var box in BatchHosts.Children.OfType<CheckBox>()) box.IsChecked = AllBatch.IsChecked;
    }
    private async void MoveBatch(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        List<string> errors = [];
        var hosts = ChosenHosts();
        foreach (var host in hosts)
        {
            var result = await _library.SaveAsync(host with { Group = _groups.ElementAtOrDefault(BatchGroup.SelectedIndex - 1) }, _windowToken);
            if (!result.Succeeded) errors.Add(host.Name + " · " + result.Error!.Summary);
        }
        OpenBatch(null, e);
        BatchFeedback.Text = string.Join(Environment.NewLine, errors);
        this.ShowBatchResult(hosts.Length - errors.Count, errors.Count);
    });
    private async void ConnectBatch(object? sender, RoutedEventArgs e)
    {
        var selected = ChosenHosts();
        if (selected.Length == 0 || !await NavigateAsync(WorkspaceRoutes.Workbench())) return;
        var profiles = selected.ToDictionary(profile => profile.Id);
        var requests = _openRequests.OpenTerminals(selected.Select(profile => profile.Id));
        await Task.WhenAll(requests.Select(request => OpenTerminalTabAsync(profiles[request.ProfileId], request)));
    }
    private async void ReviewBatch(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var hosts = ChosenHosts();
        _reviewedHosts = [];
        ConfirmBatch.IsVisible = false;
        var review = await _library.ReviewDeletionAsync(hosts.Select(host => host.Id).ToArray(), _windowToken);
        if (!review.Succeeded)
        {
            BatchFeedback.Text = DescribeDeletionError(review.Error!);
            return;
        }
        var byId = review.Value!.ToDictionary(row => row.Id);
        _reviewedHosts = hosts.Where(host => byId[host.Id].CanDelete).ToArray();
        BatchFeedback.Text = string.Join(Environment.NewLine, hosts.Select(host => host.Name + " · " + DescribeDeletion(byId[host.Id])));
        ConfirmBatch.Content = string.Format(TextFor("DeleteHostCount"), _reviewedHosts.Length);
        ConfirmBatch.IsVisible = _reviewedHosts.Length > 0;
    });
    private async void DeleteBatch(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var confirmed = _reviewedHosts;
        var results = await _library.DeleteConfirmedAsync(confirmed.Select(host => host.Id).ToArray(), _windowToken);
        if (_selected != null && results.TryGetValue(_selected.Id, out var selected) && selected.Succeeded)
            _selected = null;
        var refresh = await _library.LoadAsync(_windowToken);
        OpenBatch(null, e);
        var rows = confirmed.Select(host => host.Name + " · " + DescribeDeletionResult(results[host.Id])).ToList();
        if (!refresh.Succeeded) rows.Add(refresh.Error!.Summary);
        BatchFeedback.Text = string.Join(Environment.NewLine, rows);
        var removed = results.Values.Count(result => result.Succeeded);
        this.ShowBatchResult(removed, results.Count - removed);
    });

    private string DescribeDeletion(ProfileDeletionReview review) => !review.Exists ? TextFor("HostAlreadyRemoved")
        : review.CanDelete ? TextFor("CanDeleteHost")
        : string.Join(Environment.NewLine, review.References.Select(reference =>
        {
            var label = TextFor("HostRef" + reference.Kind);
            if (!string.IsNullOrWhiteSpace(reference.Name)) label += " · " + reference.Name;
            return $"{label} [{reference.Id:D}]";
        }));

    private string DescribeDeletionResult(OperationResult result) =>
        result.Error is { } error ? DescribeDeletionError(error) : TextFor("Deleted");

    private string DescribeDeletionError(SshError error)
    {
        if (error.DeletionReview is { } review) return DescribeDeletion(review);
        if (error == ProfileReferenceErrors.Unavailable) return TextFor("HostPeerUnavailable");
        if (error == ProfileReferenceErrors.Deleting) return TextFor("HostDeletionInProgress");
        return error.Summary;
    }
    private void SelectHost(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is HostLibraryViewModel.HostCard card)
        {
            DisplayHost(card.Host);
            _detailsOpenedFromCard = true;
        }
    }

    private void OnDrawerPointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        // The drawer can place an action under the pointer between the two clicks on a card.
        if (_detailsOpenedFromCard && e.ClickCount > 1)
            e.Handled = true;
        _detailsOpenedFromCard = false;
    }

    private async void DisplayHost(SshProfile host)
    {
        _selected = host;
        DetailName.Text = host.Name;
        ShowObservation(host.Id);
        DetailAddress.Text = $"{host.UserName}@{host.Endpoint.Host.Value}:{host.Endpoint.Port}";
        DetailCredential.Text = _library.Credentials.FirstOrDefault(c => c.Ref == host.CredentialRef)?.Name
            ?? TextFor("MissingCredential");
        DetailGroup.Text = host.Group?.Name ?? TextFor("Ungrouped");
        var hops = new List<string> { TextFor("Machine") };
        if (host.JumpHostProfileId is { } jump) hops.Add(_library.FindHost(jump)?.Name ?? jump.Value.ToString());
        hops.Add(host.Name);
        DetailJump.Text = string.Join(" → ", hops);
        DetailNotes.Text = string.Join(" · ", new[] { host.Tags, host.Notes }.Where(value => !string.IsNullOrWhiteSpace(value)));
        ServerTrust.Text = "";
        SetDrawer(Details);
        _confirmedDelete = null;
        DeleteHostButton.Content = TextFor("RemoveHost");
        History.Text = "";
        CredentialState.IsVisible = false;
        try
        {
            var refreshed = await _library.RefreshCredentialsAsync(_windowToken);
            var metadata = _library.Credentials.FirstOrDefault(c => c.Ref == host.CredentialRef);
            var status = !refreshed.Succeeded ? "LoadError" : VaultAccess.Locked ? "Locked" : metadata is null ? "MissingCredential" :
                !ProfileValidation.Accepts(host.AuthMethod, metadata.Kind) ? "CredentialWrongKind" :
                !(await VaultAccess.HasMaterialAsync(metadata.Ref, _windowToken)).Value ? "CredentialMissingMaterial" :
                metadata.RequiresPassphrase ? "NeedsPassphrase" : "CredentialReady";
            if (_selected?.Id == host.Id)
            {
                DetailCredential.Text = metadata?.Name ?? TextFor("MissingCredential");
                CredentialState.Text = TextFor(status);
                CredentialState.IsVisible = CredentialState.Text != DetailCredential.Text;
            }
            var keys = await Vault.TrustCatalog.ListAsync(_windowToken);
            var key = keys.Value?.FirstOrDefault(k => string.Equals(k.Host.Value, host.Endpoint.Host.Value, StringComparison.OrdinalIgnoreCase) && k.Port == host.Endpoint.Port);
            var proxies = await _proxies.ReadAsync(_windowToken);
            if (_selected?.Id == host.Id)
            {
                ServerTrust.Text = keys.Error?.Summary ?? (key is null ? TextFor("NoServerTrust") : $"{key.Decision} · {key.Fingerprint.Value}");
                if (proxies.Value is { } catalog)
                {
                    _catalog = catalog;
                    if (catalog.HostBindings.TryGetValue(host.Id.Value, out var proxyId) && catalog.Proxies.Find(p => p.Id == proxyId) is { } proxy)
                    {
                        hops.Insert(1, proxy.Name);
                        DetailJump.Text = string.Join(" → ", hops);
                    }
                }
            }
            var rows = await _sessions.HistoryAsync(host.Id, _windowToken);
            if (_selected?.Id == host.Id && rows.Value is { } entries)
                History.Text = entries.Count == 0 ? "—" : string.Join(Environment.NewLine, entries.Take(15).Select(row => $"{row.StartedAt.LocalDateTime:g} · {row.Result} · {row.EndedAt - row.StartedAt:g}"));
        }
        catch (OperationCanceledException) when (_windowToken.IsCancellationRequested) { }
    }

    private void ShowObservation(SshProfileId host)
    {
        Reachability.Text = !_probes.TryGetValue(host, out var row) ? TextFor("NotProbed") :
            $"{TextFor(row.Stage)} · {row.Endpoint.Host.Value}:{row.Endpoint.Port} · {row.MeasuredAt.LocalDateTime:T} · {row.Error?.Summary ?? $"{row.Elapsed.TotalMilliseconds:N0} ms"}";
    }
    private async void Probe(object? sender, RoutedEventArgs e)
    {
        if (_selected is not { } host) return;
        try
        {
            var plan = await NetworkInventory.PlanRouteAsync(host, _windowToken);
            if (plan.Value is null)
            {
                Reachability.Text = plan.Error!.Summary;
                this.ShowMessage(plan.Error.Summary, MessageType.Error);
                return;
            }
            var result = await NetworkInventory.DiagnoseAsync(plan.Value, _windowToken);
            if (result.Value?.Observation is { } observation) { _probes[host.Id] = observation; ApplyHostFilters(); }
            if (_selected?.Id == host.Id) ShowObservation(host.Id);
            var error = result.Error ?? result.Value?.Observation?.Error ?? result.Value?.Errors.FirstOrDefault();
            this.ShowResult(error, TextFor("OperationCompleted"));
        }
        catch (OperationCanceledException) when (_windowToken.IsCancellationRequested) { }
    }
    private void QuickConnect(object? sender, RoutedEventArgs e)
    {
        BeginEdit(null); _quick = true; EditorTitle.Text = TextFor("QuickConnect"); SaveHostButton.Content = TextFor("QuickConnect");
    }
    private void DuplicateHost(object? sender, RoutedEventArgs e)
    {
        if (_selected is { } host) { BeginEdit(host with { Id = SshProfileId.New(), Name = host.Name + " (2)" }); _copySource = host.Id; }
    }
    private async void RemoveHost(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_selected is not { } host) return;
        if (_confirmedDelete != host.Id)
        {
            var review = await _library.ReviewDeletionAsync([host.Id], _windowToken);
            if (review.Value?.SingleOrDefault() is not { CanDelete: true })
            {
                DetailDeleteFeedback.Text = review.Error is { } error ? DescribeDeletionError(error) : DescribeDeletion(review.Value![0]);
                DetailDeleteFeedback.IsVisible = true;
                return;
            }
            _confirmedDelete = host.Id;
            DetailDeleteFeedback.IsVisible = false;
            DeleteHostButton.Content = TextFor("ConfirmDelete");
            return;
        }
        _confirmedDelete = null;
        var result = await _library.DeleteAsync(host.Id, _windowToken);
        if (!result.Succeeded)
        {
            DetailDeleteFeedback.Text = DescribeDeletionResult(result);
            DetailDeleteFeedback.IsVisible = true;
            DeleteHostButton.Content = TextFor("RemoveHost");
            return;
        }
        this.ShowResult(null, TextFor("Deleted"));
        _selected = null; SetDrawer(null); await _library.LoadAsync(_windowToken);
    });
    private void NewHost(object? sender, RoutedEventArgs e) => BeginEdit(null);
    private void EditHost(object? sender, RoutedEventArgs e) => BeginEdit(_selected, fromDetails: true);

    private void BeginEdit(SshProfile? host, bool fromDetails = false)
    {
        _copySource = null;
        _selected = host;
        _quick = false; SaveHostButton.Content = TextFor("Save");
        HostGroup.SelectedIndex = Array.FindIndex(_groups, g => host?.Group is { } group &&
            (group.Id.HasValue ? g.Id == group.Id : g.Name == group.Name)) + 1;
        EditorTitle.Text = TextFor(host is null ? "NewHost" : "EditHost");
        HostNameInput.Text = host?.Name;
        AddressInput.Text = host?.Endpoint.Host.Value;
        PortInput.Text = (host?.Endpoint.Port ?? 22).ToString(CultureInfo.InvariantCulture);
        UserInput.Text = host?.UserName;
        NotesInput.Text = host?.Notes;
        HostTagsField.IsVisible = !fromDetails;
        HostEditorExitButton.Classes.Set("fromDetails", fromDetails);
        TagsInput.Text = host?.Tags;
        var terminal = host?.TerminalProfile;
        HostFont.Text = terminal?.FontFamily;
        HostFontSize.Text = terminal?.FontSize?.ToString();
        HostEncoding.Text = terminal?.DefaultEncoding;
        HostScrollback.Text = terminal?.Scrollback?.MaxLines.ToString();
        var themeNames = new List<string> { TextFor("InheritTerminal"), TextFor("Light"), TextFor("Dark") };
        if (terminal?.Theme is { Name: { } legacy } && legacy is not ("Light" or "Dark"))
            themeNames.Add(legacy);
        HostTerminalTheme.ItemsSource = themeNames;
        HostTerminalTheme.SelectedIndex = terminal?.Theme?.Name switch { null => 0, "Light" => 1, "Dark" => 2, _ => 3 };
        TerminalOptionsEditor.IsExpanded = false;
        CredentialInput.SelectedItem = _library.Credentials.FirstOrDefault(c => c.Ref == host?.CredentialRef);
        SetDrawer(HostForm);
        HostNameInput.Focus();
    }

    private void CancelEdit(object? sender, RoutedEventArgs e)
    {
        if (_selected is null)
            SetDrawer(null);
        else
            DisplayHost(_selected);
    }

    private async void SaveHost(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (!int.TryParse(PortInput.Text, out var port) || port is < 1 or > 65535)
        {
            ErrorAt(PortInput, "InvalidPort");
            return;
        }
        if (CredentialInput.SelectedItem is not CredentialMetadata credential ||
            !Enum.TryParse<SshAuthMethod>(credential.Kind.ToString(), out var method) ||
            !ProfileValidation.Accepts(method, credential.Kind))
        {
            ErrorAt(CredentialInput, "InvalidCredential");
            return;
        }
        var address = AddressInput.Text?.Trim();
        string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var encoding = Optional(HostEncoding.Text);
        if (!Core.Settings.SettingsValidation.IsSupportedEncoding(encoding))
        {
            ErrorAt(HostEncoding, "InvalidTerminalEncoding");
            return;
        }
        double? fontSize = null;
        if (Optional(HostFontSize.Text) is { } sizeText)
        {
            if (!double.TryParse(sizeText, out var size) || !double.IsFinite(size) || size <= 0) { ErrorAt(HostFontSize, "PositiveNumber"); return; }
            fontSize = size;
        }
        TerminalScrollbackSettings? scrollback = null;
        if (Optional(HostScrollback.Text) is { } linesText)
        {
            if (!int.TryParse(linesText, out var lines) || lines < 0) { ErrorAt(HostScrollback, "InvalidScrollback"); return; }
            scrollback = new(lines);
        }
        var theme = HostTerminalTheme.SelectedIndex switch
        {
            1 => new TerminalThemeRef("Light"), 2 => new TerminalThemeRef("Dark"), 3 => _selected?.TerminalProfile?.Theme, _ => null
        };
        var overrides = new TerminalProfile(Optional(HostFont.Text), fontSize, theme, scrollback, encoding, _selected?.TerminalProfile?.InitialSize);
        var draft = new SshProfile(_selected?.Id ?? SshProfileId.New(), _quick && string.IsNullOrWhiteSpace(HostNameInput.Text) ? address ?? "" : HostNameInput.Text?.Trim() ?? "",
            new SshEndpoint(string.IsNullOrEmpty(address) ? default : new HostName(address), port),
            UserInput.Text?.Trim() ?? "", method, credential.Ref, _groups.ElementAtOrDefault(HostGroup.SelectedIndex - 1), overrides == new TerminalProfile() ? null : overrides,
            _selected?.JumpHostProfileId, NotesInput.Text, TagsInput.Text);
        if (_quick)
        {
            var validation = ProfileValidation.Validate(draft);
            if (!validation.Succeeded) { ShowSaveError(validation.Error!); return; }
            _selected = draft; _quick = false;
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                if (_windowToken.IsCancellationRequested) return;
                _selected = draft; await OpenTerminalAsync(true, temporary: true);
                if (_selected == draft) _selected = null;
            });
            return;
        }
        var result = await _library.SaveAsync(draft, _windowToken);
        if (!result.Succeeded)
        {
            ShowSaveError(result.Error!);
            return;
        }
        if (_copySource is { } source)
        {
            var copied = await _proxies.CopyReferenceAsync(source, draft.Id, _windowToken);
            if (!copied.Succeeded) { this.ShowMessage(copied.Error!.Summary, MessageType.Error); return; }
            _copySource = null;
        }
        DisplayHost(draft);
        this.ShowMessage(TextFor("HostSaved"), MessageType.Success);
    });

    private void NewPassword(object? sender, RoutedEventArgs e)
    {
        _passwordFromHost = HostForm.IsVisible;
        CredentialNameInput.Text = null;
        PasswordInput.Text = null;
        SetDrawer(PasswordForm);
        CredentialNameInput.Focus();
    }

    private void CancelPassword(object? sender, RoutedEventArgs e)
    {
        PasswordInput.Text = null;
        SetDrawer(_passwordFromHost ? HostForm : null);
    }

    private async void SavePassword(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(CredentialNameInput.Text))
        {
            ErrorAt(CredentialNameInput, "FieldRequired");
            return;
        }
        if (string.IsNullOrEmpty(PasswordInput.Text))
        {
            ErrorAt(PasswordInput, "FieldRequired");
            return;
        }
        var saved = await _library.CreatePasswordAsync(CredentialNameInput.Text, PasswordInput.Text, _windowToken);
        if (!saved.Succeeded)
        {
            ErrorAt(PasswordInput, "SaveError");
            return;
        }
        PasswordInput.Text = null;
        SetDrawer(_passwordFromHost ? HostForm : null);
        if (_passwordFromHost)
            CredentialInput.SelectedItem = saved.Value;
        this.ShowMessage(TextFor("Saved"), MessageType.Success);
    });

    private void ShowSaveError(SshError error)
    {
        var (control, message) = error.Detail switch
        {
            nameof(SshProfile.Name) => ((Control)HostNameInput, "FieldRequired"),
            nameof(SshEndpoint.Host) => (AddressInput, "FieldRequired"),
            nameof(SshProfile.UserName) => (UserInput, "FieldRequired"),
            nameof(SshProfile.CredentialRef) => (CredentialInput, "InvalidCredential"),
            _ => (SaveHostButton, "SaveError")
        };
        ErrorAt(control, message);
    }

    private void ErrorAt(Control control, string key)
    {
        FormError.Text = TextFor(key);
        this.ShowMessage(TextFor(key), MessageType.Error);
        FormError.IsVisible = true;
        control.Focus();
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy || _windowToken.IsCancellationRequested)
            return;
        _busy = true;
        try
        {
            IsEnabled = false;
            FormError.IsVisible = false;
            await action();
        }
        catch (OperationCanceledException) when (_windowToken.IsCancellationRequested) { }
        finally
        {
            IsEnabled = true;
            _busy = false;
        }
    }
}
