using System.Diagnostics;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Desktop.Composition;
using AtomSSH.Desktop.Hosts;
using AtomSSH.Desktop.Sftp;
using AtomSSH.Desktop.Terminal;
using AtomSSH.Desktop.Transfers;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.Sftp;
using AtomUI.City.Core.Hosting;
using AtomUI.City.Core.Diagnostics;
using AtomUI.City.Presentation;
using AtomUI.City.Core.Modularity;
using INavMenuItem = AtomUI.Desktop.Controls.INavMenuItem;
using NavMenuNode = AtomUI.Desktop.Controls.NavMenuNode;
using MessageCard = AtomUI.Desktop.Controls.MessageCard;
using MessageType = AtomUI.Desktop.Controls.MessageType;
using AtomToolTip = AtomUI.Desktop.Controls.ToolTip;
using AtomTextBlock = AtomUI.Desktop.Controls.TextBlock;
using AtomUI.Icons.AntDesign;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Desktop.Tests;

public sealed partial class HostLibraryWindowTests
{
    [Fact]
    public Task HostEditorPreservesInputOnErrorAndRestoresProfileWithSameCredentialAfterRestart()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var uiThread = new Thread(() =>
        {
            try
            {
                RunScenario();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        })
        { IsBackground = true };
        if (OperatingSystem.IsWindows())
            uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(ReviewDirectory is null ? 60 : 120));
    }

    internal static void RunScenario()
    {
        var directory = Directory.CreateTempSubdirectory("AtomSSH.HostLibrary-");
        if (ReviewDirectory is not null) System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
        var native = Environment.GetEnvironmentVariable("ATOMSSH_NATIVE_UI_TEST") == "1";
        try
        {
            var credential = new CredentialMetadata(CredentialRef.New(), CredentialKind.Password, "Ops");
            using (var host = StartHost(directory.FullName))
            {
                var group = new SshProfileGroup("Build servers", Guid.NewGuid());
                Assert.True(host.Services.GetRequiredService<IProfileGroupRepository>().SaveAsync(group, default).GetAwaiter().GetResult().Succeeded);
                if (!OperatingSystem.IsWindows() && !native)
                    SeedCatalog(host, credential);
                var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var builder = AppBuilder.Configure(() => new DesktopApplication(host));
                if (native)
                    builder.UsePlatformDetect();
                else
                    builder.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
                builder.SetupWithLifetime(lifetime);
                var window = Assert.IsType<HostLibraryWindow>(lifetime.MainWindow);
                window.Show();
                try
                {
                    WaitUntil(() => window.IsEnabled && window.LibraryPane.IsVisible && window.PageOutlet.Content == window.LibraryPane);
                    VerifyGroupActionsInFlyout(window, group);
                    Assert.True(window.MainNavigation.IsInlineCollapsed);
                    SetSidebarCollapsed(window, false);
                    Click(window.NewHostButton);
                    window.HostNameInput.Text = "Build host";
                    window.AddressInput.Text = "build.invalid";
                    window.PortInput.Text = "70000";
                    window.UserInput.Text = "operator";
                    window.NotesInput.Text = "Release build";
                    SetSidebarCollapsed(window, true);
                    Assert.True(window.HostForm.IsVisible);
                    Assert.Equal("Build host", window.HostNameInput.Text);
                    VerifySidebarHoverAndExpand(window);
                    VerifySidebarReversal(window);
                    VerifyFailedPageLoad(window, host, directory);
                    if (OperatingSystem.IsWindows() || native)
                    {
                        Click(window.CreateHostCredentialButton);
                        window.CredentialNameInput.Text = "Ops";
                        window.PasswordInput.Text = "local-test-only";
                        Click(window.SavePasswordButton);
                        WaitUntil(() => window.HostForm.IsVisible && window.IsEnabled);
                        credential = Assert.IsType<CredentialMetadata>(window.CredentialInput.SelectedItem);
                        Assert.True(string.IsNullOrEmpty(window.PasswordInput.Text));
                    }
                    else
                        window.CredentialInput.SelectedItem = credential;
                    Click(window.SaveHostButton);
                    Assert.True(window.FormError.IsVisible);
                    WaitUntil(() => ActiveMessages(window).Any(card => card.MessageType == MessageType.Error && card.Message == window.FormError.Text));
                    Assert.Equal("Build host", window.HostNameInput.Text);
                    window.PortInput.Text = "2222";
                    Click(window.SaveHostButton);
                    WaitUntil(() => window.IsEnabled && window.Details.IsVisible);
                    WaitUntil(() => HasSuccess(window, "HostSaved"));
                    Assert.InRange(ActiveMessages(window).Count(), 1, 2);
                    Assert.Equal("Ops", window.DetailCredential.Text);
                }
                finally
                {
                    CloseAndStop(window, host);
                }
            }
            using var restartedHost = StartHost(directory.FullName);
            var secondLifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var restored = DesktopApplication.CreateMainWindow(restartedHost, secondLifetime);
            restored.Show();
            try
            {
                var model = Assert.IsType<HostLibraryViewModel>(restored.DataContext);
                WaitUntil(() => model.VisibleHosts.Count == 1);
                Assert.True(restored.MainNavigation.IsInlineCollapsed);
                SetSidebarCollapsed(restored, false);
                var profile = Assert.Single(model.VisibleHosts);
                Assert.Equal(("Build host", "build.invalid", 2222, "operator", "Release build"),
                    (profile.Name, profile.Endpoint.Host.Value, profile.Endpoint.Port, profile.UserName, profile.Notes));
                Assert.Equal(credential.Ref, profile.CredentialRef);
                Assert.Equal("NavHosts", Assert.IsType<NavMenuNode>(restored.MainNavigation.SelectedItem).ItemKey?.Value);
                Assert.Equal(credential, Assert.Single(model.Credentials));
                if (OperatingSystem.IsWindows() || native)
                {
                    VerifyStoredPassword(restartedHost, credential);
                    if (!string.IsNullOrWhiteSpace(LoopbackServer.Python))
                        VerifyIndependentSftp(restored, directory, restartedHost);
                }
                GoTo(restored, "Settings");
                Assert.True(restored.TransferPreferences.IsVisible);
                VerifySettingsNavigation(restored);
                ClickMenuItem(restored, restored.MainNavigation, "NavProxy");
                ClickMenuItem(restored, restored.MainNavigation, "Monitoring");
                WaitUntil(() => restored.PageOutlet.Content == restored.MonitorDashboard && restored.MonitorDashboard.IsVisible);
                Assert.Equal("Monitoring", restored.MainNavigation.SelectedItem?.ItemKey?.Value);
                GoTo(restored, "Workbench");
                var snippetButton = restored.EmptyWorkspace.Children.OfType<Button>()
                    .Single(button => Equals(button.Content, Avalonia.Application.Current!.Resources["Snippets"]));
                Click(snippetButton);
                WaitUntil(() => restored.PageOutlet.Content == restored.SnippetLibrary && restored.SnippetLibrary.IsVisible);
                Assert.Equal("Workbench", restored.MainNavigation.SelectedItem?.ItemKey?.Value);
                SetSidebarCollapsed(restored, true);
                foreach (var key in new[] { "Workbench", "NavHosts", "Monitoring", "Keychain", "NavProxy", "Forwards", "Settings" })
                    GoTo(restored, key);
                Assert.True(restored.TransferPreferences.IsVisible);
                GoTo(restored, "NavHosts");
                Click(restored.ImportHostButton);
                WaitUntil(() => restored.ImportFiles.IsVisible && restored.PageOutlet.Content == restored.ImportFiles);
                Assert.Equal("NavHosts", Assert.IsType<NavMenuNode>(restored.MainNavigation.SelectedItem).ItemKey?.Value);
                Assert.True(restored.MainNavigation.Focus(NavigationMethod.Tab));
                PressFocused(restored, Key.Down);
                PressFocused(restored, Key.Enter);
                WaitUntil(() => restored.MonitorDashboard.IsVisible && restored.PageOutlet.Content == restored.MonitorDashboard);
                Assert.Equal("Monitoring", Assert.IsType<NavMenuNode>(restored.MainNavigation.SelectedItem).ItemKey?.Value);
                SetSidebarCollapsed(restored, false);
                VerifyHostDeletionPreview(restored, restartedHost, profile);
                if ((OperatingSystem.IsWindows() || native) && !string.IsNullOrWhiteSpace(LoopbackServer.Python))
                    VerifyPrivateKeyLogin(restored, directory, restartedHost);
            }
            finally
            {
                CloseAndStop(restored, restartedHost);
            }

        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void VerifyGroupActionsInFlyout(HostLibraryWindow window, SshProfileGroup group)
    {
        var picker = window.GroupFilterButton.Flyout!;
        ClickCenter(window, window.GroupFilterButton);
        IEnumerable<Button> GroupButtons() => window.GroupFilter.GetVisualDescendants().OfType<Button>()
            .Where(button => button.Name == "GroupMore" && button.DataContext is GroupChoice choice && choice.Group?.Id == group.Id);
        WaitUntil(() => GroupButtons().Any());
        var more = Assert.Single(GroupButtons());
        var popupRoot = TopLevel.GetTopLevel(more);
        Assert.NotNull(popupRoot);
        Click(more);
        Assert.True(picker.IsOpen && window.RenameGroupButton.IsEffectivelyVisible && window.DeleteGroupButton.IsEffectivelyVisible);
        Assert.Equal(group.Id, Assert.IsType<SshProfileGroup>(window.GroupActionsPanel.DataContext).Id);
        Assert.Same(popupRoot, TopLevel.GetTopLevel(window.RenameGroupButton));
        picker.Hide();
        WaitUntil(() => !window.GroupActionsPanel.IsVisible);
        Assert.Null(window.GroupActionsPanel.DataContext);
    }

    private static IApplicationHost StartHost(string dataDirectory)
    {
        var builder = Program.CreateHostBuilder([]);
        builder.Configuration["AtomSSH:DataDirectory"] = dataDirectory;
        builder.UseModule<AtomSSHDesktopModule>();
        var host = builder.Build();
        host.StartAsync().GetAwaiter().GetResult();
        return host;
    }

    private static void VerifyFailedPageLoad(HostLibraryWindow window, IApplicationHost host, DirectoryInfo directory)
    {
        var outlet = Assert.Single(host.Services.GetRequiredService<IPresentationRuntime>().Windows).GetOutlet("primary");
        var previous = outlet.CurrentEntry!;
        Assert.Equal(WorkspaceRoutes.Hosts().Id, previous.RouteId);
        var settings = Path.Combine(directory.FullName, "settings.json");
        var saved = File.Exists(settings) ? File.ReadAllBytes(settings) : null;
        try
        {
            File.WriteAllText(settings, "{");
            ClickMenuItem(window, window.MainNavigation, "Settings");
            WaitUntil(() => window.MainNavigation.SelectedItem?.ItemKey?.Value == "NavHosts" &&
                window.StatusText.Text == (string)Avalonia.Application.Current!.Resources["LoadError"]!);
            Assert.Same(previous, outlet.CurrentEntry);
            Assert.Same(window.LibraryPane, window.PageOutlet.Content);
            Assert.True(window.HostForm.IsVisible);
            Assert.Equal("Build host", window.HostNameInput.Text);
            Assert.Contains(host.Services.GetRequiredService<IHostDiagnostics>().Records, record =>
                record.Context.GetValueOrDefault("status") == nameof(RoutePresentationResultStatus.PresentationFailedRouteRestored));
        }
        finally
        {
            if (saved is null) File.Delete(settings);
            else File.WriteAllBytes(settings, saved);
        }
    }

    private static void VerifyHostDeletionPreview(HostLibraryWindow window, IApplicationHost host, AtomSSH.Core.Profiles.SshProfile jump)
    {
        var token = CancellationToken.None;
        var profiles = host.Services.GetRequiredService<ISshProfileRepository>();
        var dependent = jump with { Id = SshProfileId.New(), Name = "Via build", JumpHostProfileId = jump.Id };
        var saveHost = profiles.SaveAsync(dependent, token);
        WaitUntil(() => saveHost.IsCompleted);
        Assert.True(saveHost.Result.Succeeded);
        var proxies = host.Services.GetRequiredService<AtomSSH.Core.Network.IProxyRepository>();
        var proxy = new AtomSSH.Core.Network.ProxyProfile(Guid.NewGuid(), "Shared proxy", AtomSSH.Core.Network.ProxyProtocol.Socks5, "localhost", 1080);
        Assert.True(proxies.SaveAsync(proxy, token).GetAwaiter().GetResult().Succeeded);
        Assert.True(proxies.BindAsync(jump.Id, proxy.Id, token).GetAwaiter().GetResult().Succeeded);
        Assert.True(proxies.BindAsync(dependent.Id, proxy.Id, token).GetAwaiter().GetResult().Succeeded);
        var rule = new AtomSSH.Core.PortForwarding.PortForwardProfile(Guid.NewGuid(), "Build tunnel", jump.Id,
            AtomSSH.Core.PortForwarding.PortForwardKind.Local, new("localhost", 25432), new("localhost", 5432));
        var saveRule = host.Services.GetRequiredService<IPortForwardProfileRepository>().SaveAsync(rule, token);
        WaitUntil(() => saveRule.IsCompleted);
        Assert.True(saveRule.Result.Succeeded);
        var model = Assert.IsType<HostLibraryViewModel>(window.DataContext);
        var refresh = model.LoadAsync(token);
        WaitUntil(() => refresh.IsCompleted);
        Assert.True(refresh.Result.Succeeded);
        GoTo(window, "NavHosts");
        Click(window.MoreHostButton);
        Assert.True(window.HostActionsMenu.IsOpen);
        window.BatchHostsMenuItem.RaiseEvent(new RoutedEventArgs(AtomUI.Desktop.Controls.MenuItem.ClickEvent));
        window.HostActionsMenu.Close();
        Assert.True(window.Batch.IsVisible);
        foreach (var box in window.BatchHosts.Children.OfType<AtomUI.Desktop.Controls.CheckBox>())
            box.IsChecked = Equals(box.Content, dependent.Name) || Equals(box.Content, jump.Name);
        Click(window.ReviewHostDeletion);
        WaitUntil(() => window.ConfirmBatch.IsVisible && window.IsEnabled);
        Assert.Equal(string.Format((string)Avalonia.Application.Current!.Resources["DeleteHostCount"]!, 1), window.ConfirmBatch.Content);
        Assert.Contains(rule.Name, window.BatchFeedback.Text);
        Assert.Contains(dependent.Id.Value.ToString(), window.BatchFeedback.Text);
        Assert.Contains(rule.Id.ToString(), window.BatchFeedback.Text);
        var data = host.Services.GetRequiredService<AtomSSH.Infrastructure.Configuration.AtomSshDataDirectory>();
        using (var peer = ProfilePeerWorker.Start("hold-browser", new DirectoryInfo(data.RootPath), dependent.Id))
        {
            try
            {
                var ready = peer.StandardOutput.ReadLineAsync();
                WaitUntil(() => ready.IsCompleted);
                var browserId = Guid.Parse(ready.Result!);
                Click(window.ConfirmBatch);
                WaitUntil(() => !window.ConfirmBatch.IsVisible && window.IsEnabled);
                Assert.Contains((string)Avalonia.Application.Current!.Resources["HostRefSftpBrowser"]!, window.BatchFeedback.Text);
                Assert.Contains(browserId.ToString(), window.BatchFeedback.Text);
                Assert.NotNull(model.FindHost(dependent.Id));
                Capture(window, "02-host-peer-reference");
            }
            finally { ProfilePeerWorker.StopAsync(peer).GetAwaiter().GetResult(); }
        }
        foreach (var box in window.BatchHosts.Children.OfType<AtomUI.Desktop.Controls.CheckBox>())
            box.IsChecked = Equals(box.Content, dependent.Name);
        using (var peer = ProfilePeerWorker.Start("unresponsive", new DirectoryInfo(data.RootPath), dependent.Id))
        {
            try
            {
                var ready = peer.StandardOutput.ReadLineAsync();
                WaitUntil(() => ready.IsCompleted);
                Assert.Equal("ready", ready.Result);
                Click(window.ReviewHostDeletion);
                var expected = (string)Avalonia.Application.Current!.Resources["HostPeerUnavailable"]!;
                WaitUntil(() => window.IsEnabled && window.BatchFeedback.Text == expected);
                Assert.False(window.ConfirmBatch.IsVisible);
            }
            finally { ProfilePeerWorker.StopAsync(peer).GetAwaiter().GetResult(); }
        }
        Click(window.ReviewHostDeletion);
        WaitUntil(() => window.ConfirmBatch.IsVisible && window.IsEnabled);
        var tempFile = data.ProfilesFile + ".tmp";
        Directory.CreateDirectory(tempFile);
        try
        {
            Click(window.ConfirmBatch);
            WaitUntil(() => !window.ConfirmBatch.IsVisible && window.IsEnabled);
            Assert.Contains(dependent.Name, window.BatchFeedback.Text);
            Assert.Contains("could not be written", window.BatchFeedback.Text);
            Assert.NotNull(model.FindHost(dependent.Id));
            Assert.Equal(proxy.Id, proxies.ReadAsync(token).GetAwaiter().GetResult().Value!.HostBindings[dependent.Id.Value]);
        }
        finally { Directory.Delete(tempFile); }
        foreach (var box in window.BatchHosts.Children.OfType<AtomUI.Desktop.Controls.CheckBox>())
            box.IsChecked = Equals(box.Content, dependent.Name);
        Click(window.ReviewHostDeletion);
        WaitUntil(() => window.ConfirmBatch.IsVisible && window.IsEnabled);
        Click(window.ConfirmBatch);
        WaitUntil(() => !window.ConfirmBatch.IsVisible && window.IsEnabled);
        Assert.Null(model.FindHost(dependent.Id));
        Assert.NotNull(model.FindHost(jump.Id));
        var after = proxies.ReadAsync(token).GetAwaiter().GetResult().Value!;
        Assert.Equal(proxy.Id, after.HostBindings[jump.Id.Value]);
        Assert.False(after.HostBindings.ContainsKey(dependent.Id.Value));
    }

    private static void AssertForwardedBanner(int port)
    {
        using var client = new System.Net.Sockets.TcpClient { ReceiveTimeout = 3000 };
        client.Connect("127.0.0.1", port);
        using var reader = new StreamReader(client.GetStream());
        Assert.StartsWith("SSH-2.0-", reader.ReadLine());
    }

    private static void VerifyIndependentSftp(HostLibraryWindow window, DirectoryInfo directory, IApplicationHost app)
    {
        using var server = new LoopbackServer(directory.FullName);
        Click(window.NewHostButton);
        window.HostNameInput.Text = "Loopback";
        window.TerminalOptionsEditor.IsExpanded = true;
        window.HostFontSize.Text = "16";
        window.AddressInput.Text = "127.0.0.1";
        window.PortInput.Text = server.Port.ToString();
        window.UserInput.Text = "operator";
        Click(window.CreateHostCredentialButton);
        window.CredentialNameInput.Text = "Loopback credential";
        window.PasswordInput.Text = "loopback-test-only";
        Click(window.SavePasswordButton);
        WaitUntil(() => window.HostForm.IsVisible && window.IsEnabled);
        Click(window.SaveHostButton);
        WaitUntil(() => window.Details.IsVisible && window.IsEnabled);
        Capture(window, "02-host-manager");
        if (ReviewDirectory is not null)
        {
            Click(window.CloseDrawerButton);
            Capture(window, "02-host-manager-list");
            SetSidebarCollapsed(window, true, "01-collapse");
            Capture(window, "02-host-manager-collapsed");
            VerifySidebarHoverAndExpand(window, "sidebar-tip-zh-light", "02-expand");
            VerifySidebarReversal(window, record: true);
        }
        window.UpdateLayout();
        var other = window.LibraryPane.GetVisualDescendants().OfType<Button>().Single(b =>
            b.Name == "HostCardNameButton" && b.DataContext is HostLibraryViewModel.HostCard { Host.Name: "Build host" });
        Click(other);
        Assert.Equal("Build host", window.DetailName.Text);
        var cardButton = window.LibraryPane.GetVisualDescendants().OfType<Button>().First(b =>
            b.DataContext is HostLibraryViewModel.HostCard card && card.Host.Name == "Loopback" &&
            Equals(b.Content, Avalonia.Application.Current!.Resources["CardTerminal"]));
        Click(cardButton);
        WaitUntil(() => window.CurrentTerminal.Content is TerminalTab);
        var terminal = Assert.IsType<TerminalTab>(window.CurrentTerminal.Content);
        Assert.Equal("Loopback", terminal.Profile.Name);
        WaitUntil(() => terminal.TrustPanel.IsVisible);
        var trust = app.Services.GetRequiredService<IHostKeyTrustStore>();
        var endpoint = terminal.Profile.Endpoint;
        Assert.Contains((string)Avalonia.Application.Current!.Resources["TargetHost"]!, terminal.TrustDescription.Text);
        var time = DateTimeOffset.UtcNow;
        var competing = new KnownHostEntry(endpoint.Host, endpoint.Port, "ssh-ed25519",
            new("SHA256", Convert.ToBase64String(new byte[32]).TrimEnd('=')), time, time, HostKeyTrustDecision.Trusted);
        Assert.True(trust.SaveAsync(competing, CancellationToken.None).GetAwaiter().GetResult().Succeeded);
        Click(terminal.ConfirmTrustButton);
        WaitUntil(() => terminal.TrustPanel.IsVisible && terminal.TrustDescription.Text!.Contains(competing.Fingerprint.Value));
        Assert.Contains((string)Avalonia.Application.Current.Resources["TrustRecordChanged"]!, terminal.TrustDescription.Text);
        Assert.False(File.Exists(server.LoginLog));
        Assert.Equal(competing, trust.FindAsync(endpoint.Host, endpoint.Port, CancellationToken.None).GetAwaiter().GetResult().Value);
        Capture(window, "01-fingerprint-record-changed");
        Click(terminal.ConfirmTrustButton);
        WaitUntil(() => terminal.SftpButton.IsVisible);
        var sessionId = terminal.SessionId!.Value;
        SetSidebarCollapsed(window, true);
        SetSidebarCollapsed(window, false);
        Assert.Same(terminal, window.CurrentTerminal.Content);
        Assert.Equal(sessionId, terminal.SessionId);
        VerifyNewChannelPreferences(window, terminal);
        Capture(window, "01-terminal-workbench");
        Click(terminal.ClosePaneButton);
        WaitUntil(() => terminal.Panes.Children.Count == 1 && !terminal.ClosePaneButton.IsVisible);
        Assert.Single(File.ReadAllLines(server.LoginLog));
        var monitor = app.Services.GetRequiredService<AtomSSH.Application.Monitoring.MonitorAppService>();
        var testPanel = new AtomSSH.Core.Monitoring.MonitorPanel(Guid.NewGuid(), "Fixture metrics", false, 80, new() { { terminal.Profile.Id.Value, null } });
        var enable = monitor.SaveAsync(testPanel, false, CancellationToken.None);
        WaitUntil(() => enable.IsCompleted);
        Assert.True(enable.Result.Succeeded);
        WaitUntil(() => monitor.ForPanel(testPanel.Id, terminal.Profile.Id.Value).Sample?.Metrics.ContainsKey("RAM %") == true);
        Assert.Equal(75, monitor.ForPanel(testPanel.Id, terminal.Profile.Id.Value).Sample!.Metrics["RAM %"]);
        if (ReviewDirectory is not null)
        {
            GoTo(window, "Monitoring");
            Capture(window, "05-monitor");
            Click(window.MonitorDashboard.PanelSettingsButton);
            Capture(window, "05-monitor-editor");
            GoTo(window, "Workbench");
        }
        var disable = monitor.SaveAsync(testPanel, true, CancellationToken.None);
        WaitUntil(() => disable.IsCompleted);
        Assert.True(disable.Result.Succeeded);
        Assert.Single(File.ReadAllLines(server.LoginLog));
        using var reserve = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        reserve.Start();
        var bindPort = ((System.Net.IPEndPoint)reserve.LocalEndpoint).Port;
        reserve.Stop();
        Click(terminal.RulesButton);
        var forwards = window.Forwarding;
        WaitUntil(() => forwards.IsEnabled && forwards.Rules.Children.Count > 0);
        Click(forwards.NewButton);
        forwards.RuleName.Text = "Fixture tunnel";
        forwards.LocalPort.Text = bindPort.ToString();
        forwards.RemotePort.Text = server.Port.ToString();
        Click(forwards.SaveButton);
        WaitUntil(() => forwards.IsEnabled && forwards.Toggle.IsEnabled && forwards.Rules.Children.OfType<Button>().Any());
        Click(forwards.Toggle);
        WaitUntil(() => forwards.IsEnabled && Equals(forwards.Toggle.Content, Avalonia.Application.Current!.Resources["StopRule"]));
        AssertForwardedBanner(bindPort);
        GoTo(window, "NavHosts");
        Click(window.HostTerminalButton);
        WaitUntil(() => window.Workbench.IsVisible && window.CurrentTerminal.Content == terminal);
        Click(terminal.SftpButton);
        WaitUntil(() => window.CurrentTerminal.Content is SftpTab);
        var sftp = Assert.IsType<SftpTab>(window.CurrentTerminal.Content);
        WaitUntil(() => sftp.Browser.IsVisible && sftp.Browser.IsEnabled);
        Assert.Contains(sftp.RemoteList.Items.Cast<SftpItem>(), file => file.Name == "fixture.txt");
        window.UpdateLayout();
        Assert.Contains(sftp.RemoteList.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "fixture.txt");
        foreach (var (path, arrow) in new[] { (sftp.LocalPathInput, sftp.LocalPathButton), (sftp.RemotePathInput, sftp.RemotePathButton) })
        {
            var menu = Assert.IsType<DirectoryMenuFlyout>(Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(path));
            Click(arrow);
            try
            {
                WaitUntil(() => menu.IsOpen && menu.Popup.Child is { Bounds.Width: > 0 });
                var surface = Assert.IsType<AtomUI.Desktop.Controls.MenuFlyoutPresenter>(menu.Popup.Child);
                Assert.InRange(Math.Abs(surface.Bounds.Width - path.Bounds.Width), 0, 1);
                var brush = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(surface.Background);
                Assert.Equal(byte.MaxValue, brush.Color.A);
                Assert.Equal(1d, brush.Opacity);
                if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("ATOMSSH_NATIVE_UI_TEST") == "1")
                    Assert.NotSame(window, TopLevel.GetTopLevel(surface));
            }
            finally { menu.Hide(); }
        }
        Click(sftp.NewRemoteFolderButton);
        sftp.ActionName.Text = "reports";
        Click(sftp.ConfirmActionButton);
        WaitUntil(() => !sftp.FileActionPanel.IsVisible && sftp.Browser.IsEnabled);
        Assert.Contains(sftp.RemoteList.Items.Cast<SftpItem>(), file => file.Name == "reports" && file.Kind == SftpItemKind.Directory);
        var remoteName = (Button)sftp.RemoteHeader.Children[0];
        Click(remoteName);
        Assert.Contains("descending", remoteName.Classes);
        Assert.Contains("ascending", sftp.LocalHeader.Children[0].Classes);
        var directories = sftp.RemoteList.Items.Cast<SftpItem>().TakeWhile(entry => entry.Kind == SftpItemKind.Directory);
        Assert.Equal(new[] { "reports", "logs" }, directories.Select(entry => entry.Name));
        Click(remoteName);
        sftp.RemotePathInput.Text = "/logs";
        sftp.RemotePathInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        WaitUntil(() => sftp.Browser.IsEnabled && sftp.RemoteList.ItemCount == 0);
        GoTo(window, "NavHosts");
        var loopbackCard = window.LibraryPane.GetVisualDescendants().OfType<Button>().Single(button =>
            button.Name == "HostCardNameButton" && button.DataContext is HostLibraryViewModel.HostCard { Host.Name: "Loopback" });
        Click(loopbackCard);
        WaitUntil(() => window.Details.IsVisible && window.IsEnabled);
        Click(window.DeleteHostButton);
        WaitUntil(() => window.DetailDeleteFeedback.IsVisible && window.IsEnabled);
        var blockers = window.DetailDeleteFeedback.Text!;
        Assert.Contains(sessionId.Value.ToString("D"), blockers);
        foreach (var key in new[] { "HostRefSshSession", "HostRefSftpBrowser", "HostRefForwardRule", "HostRefForwardInstance" })
            Assert.Contains((string)Avalonia.Application.Current!.Resources[key]!, blockers);
        Assert.Equal(Avalonia.Application.Current!.Resources["RemoveHost"], window.DeleteHostButton.Content);
        Click(window.HostSftpButton);
        WaitUntil(() => window.Workbench.IsVisible && window.QueueDock.Child == window.TransferQueue);
        Assert.Same(sftp, window.CurrentTerminal.Content);
        Assert.Equal("/logs", sftp.RemotePathInput.Text);
        Click((Button)window.TerminalTabs.Children[0]);
        CloseTab(window, terminal);
        WaitUntil(() => window.TerminalTabs.Children.Count == 1);
        Assert.Same(sftp, window.CurrentTerminal.Content);
        Click(sftp.RemoteRefreshButton);
        WaitUntil(() => sftp.Browser.IsEnabled);
        Assert.False(sftp.RetryButton.IsVisible);
        Assert.Equal(2, File.ReadAllLines(server.LoginLog).Length);
        AssertForwardedBanner(bindPort);
        GoTo(window, "Forwards");
        WaitUntil(() => forwards.IsEnabled && forwards.Rules.Children.OfType<Button>().Any());
        Capture(window, "08-portforward-list");
        Click(forwards.Rules.Children.OfType<Button>().Single());
        Capture(window, "08-portforward");
        Click(forwards.Toggle);
        WaitUntil(() => forwards.IsEnabled && Equals(forwards.Toggle.Content, Avalonia.Application.Current!.Resources["StartRule"]));
        var history = app.Services.GetRequiredService<AtomSSH.Core.Terminal.IConnectionHistory>();
        Assert.Contains(history.ListAsync(terminal.Profile.Id.Value, CancellationToken.None).GetAwaiter().GetResult().Value!,
            row => row.Attempt == sessionId.Value && row.EndedAt.HasValue);
        using (var closed = new System.Net.Sockets.TcpClient())
            Assert.Throws<System.Net.Sockets.SocketException>(() => closed.Connect("127.0.0.1", bindPort));
        GoTo(window, "NavHosts");
        Click(window.HostSftpButton);
        WaitUntil(() => window.Workbench.IsVisible && window.QueueDock.Child == window.TransferQueue);
        var downloads = directory.CreateSubdirectory("Downloads");
        sftp.LocalPathInput.Text = downloads.FullName;
        sftp.LocalPathInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        WaitUntil(() => sftp.Browser.IsEnabled);
        sftp.RemotePathInput.Text = "/";
        sftp.RemotePathInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        WaitUntil(() => sftp.Browser.IsEnabled && sftp.RemoteList.ItemCount > 0);
        sftp.RemoteList.SelectedItem = sftp.RemoteList.Items.Cast<SftpItem>().Single(item => item.Name == "fixture.txt");
        Assert.True(sftp.DownloadButton.IsEnabled);
        Click(window.TransfersNav);
        WaitUntil(() => window.QueuePage.IsVisible && window.QueuePage.Child == window.TransferQueue);
        Assert.Equal("Workbench", Assert.IsType<NavMenuNode>(window.MainNavigation.SelectedItem).ItemKey?.Value);
        Click(window.TransferQueue.ToggleAllButton);
        GoTo(window, "NavHosts");
        Click(window.HostSftpButton);
        WaitUntil(() => window.Workbench.IsVisible && window.QueueDock.Child == window.TransferQueue);
        Click(sftp.DownloadButton);
        WaitUntil(() => sftp.Browser.IsEnabled);
        Assert.Same(window.TransferQueue, window.QueueDock.Child);
        WaitUntil(() => window.TransferQueue.TaskList.ItemCount > 0);
        Capture(window, "03-transfer-center");
        CloseTab(window, sftp);
        WaitUntil(() => window.EmptyWorkspace.IsVisible);
        Click(window.TransfersNav);
        WaitUntil(() => window.TransferQueue.TaskList.Items.Cast<TransferQueuePane.Row>()
            .Any(row => row.Item.Progress.Status == TransferStatus.Paused));
        window.Close();
        WaitUntil(() => window.ExitPanel.IsVisible);
        Click(window.KeepWorkingButton);
        Assert.True(window.IsVisible);
        Click(window.TransferQueue.ToggleAllButton);
        WaitUntil(() => window.TransferQueue.TaskList.Items.Cast<TransferQueuePane.Row>()
            .Any(row => row.Item.Progress.Status == TransferStatus.Succeeded));
        Assert.Equal("AtomSSH", File.ReadAllText(Path.Combine(downloads.FullName, "fixture.txt")));
        var proxies = app.Services.GetRequiredService<AtomSSH.Application.Network.ProxyAppService>();
        foreach (var (type, port) in new[] { (AtomSSH.Core.Network.ProxyProtocol.Socks5, server.SocksPort), (AtomSSH.Core.Network.ProxyProtocol.HttpConnect, server.HttpPort) })
        {
            var proxy = new AtomSSH.Core.Network.ProxyProfile(Guid.NewGuid(), "Loopback", type, "127.0.0.1", port);
            if (ReviewDirectory is not null)
            {
                var save = proxies.SaveAsync(proxy, CancellationToken.None);
                WaitUntil(() => save.IsCompleted);
                Assert.True(save.Result.Succeeded);
            }
            var check = proxies.TestAsync(terminal.Profile, proxy, CancellationToken.None);
            WaitUntil(() => check.IsCompleted);
            Assert.True(check.Result.Succeeded, check.Result.Error?.Summary);
        }
        if (ReviewDirectory is not null)
        {
            GoTo(window, "NavProxy");
            WaitUntil(() => window.NetworkRoutes.IsEnabled && window.NetworkRoutes.Assets.ItemCount == 2);
            Capture(window, "07-proxy-list");
            window.NetworkRoutes.Assets.SelectedIndex = 0;
            Capture(window, "07-proxy");
            GoTo(window, "Keychain");
            WaitUntil(() => window.Vault.Entry.ItemCount == 2);
            Capture(window, "06-keychain-list");
            Click(window.Vault.NewCredentialButton);
            Capture(window, "06-keychain");
        }
        var vault = app.Services.GetRequiredService<IVaultAccess>();
        Assert.True(vault.ChangePasswordAsync("fixture-unlock-only", CancellationToken.None).GetAwaiter().GetResult().Succeeded);
        vault.Lock();
        Assert.True(vault.Locked);
        Assert.False(vault.Unlock("incorrect").Succeeded);
        Assert.True(vault.Unlock("fixture-unlock-only").Succeeded);
        VerifyStoredPassword(app, new CredentialMetadata(terminal.Profile.CredentialRef!.Value, CredentialKind.Password, "Loopback credential"), "loopback-test-only");
        Assert.True(vault.ChangePasswordAsync(null, CancellationToken.None).GetAwaiter().GetResult().Succeeded);
        GoTo(window, "Settings");
        WaitUntil(() => window.TransferPreferences.FingerprintMode.SelectedIndex == 0);
        Capture(window, "04-settings");
        if (ReviewDirectory is not null)
        {
            var settings = window.TransferPreferences;
            WaitForMessageExpiry(window);
            settings.LanguageChoice.SelectedIndex = 1;
            WaitUntil(() => settings.IsEnabled && HasSuccess(window, "SettingsSaved"));
            Capture(window, "04-settings-saved-message");
            var firstSave = Assert.Single(ActiveMessages(window));
            settings.Limit.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Dispatcher.UIThread.RunJobs();
            Assert.Same(firstSave, Assert.Single(ActiveMessages(window)));
            settings.LanguageChoice.SelectedIndex = 2;
            WaitUntil(() => Equals(Avalonia.Application.Current!.Resources["Workbench"], "Workbench") && settings.IsEnabled);
            settings.ThemeChoice.SelectedIndex = 2;
            WaitUntil(() => app.Services.GetRequiredService<AtomSSH.Desktop.Localization.DesktopStrings>().Theme == "Dark" && settings.IsEnabled);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            WaitUntil(() => window.Bounds.Width <= window.MinWidth + 20);
            Capture(window, "04-settings-en-dark-compact");
            VerifyLogPickerLayout(settings);
            GoTo(window, "Keychain");
            Click(window.Vault.NewCredentialButton);
            Capture(window, "06-keychain-en-dark-compact");
            SetSidebarCollapsed(window, true);
            Capture(window, "06-keychain-en-dark-collapsed");
            VerifySidebarHoverAndExpand(window, "sidebar-tip-en-dark");
            window.Width = 1180;
            window.Height = 760;
            GoTo(window, "Settings");
            WaitUntil(() => settings.IsEnabled && settings.LanguageChoice.SelectedIndex == 2);
        }
        window.TransferPreferences.FingerprintMode.SelectedIndex = 1;
        WaitUntil(() => window.TransferPreferences.IsEnabled && HasSuccess(window, "SettingsSaved"));
        GoTo(window, "NavHosts");
        Click(window.HostTerminalButton);
        WaitUntil(() => window.CurrentTerminal.Content is TerminalTab);
        var verified = Assert.IsType<TerminalTab>(window.CurrentTerminal.Content);
        WaitUntil(() => verified.TrustPanel.IsVisible);
        Assert.False(window.IdentityPanel.IsVisible);
        Click(verified.ConfirmTrustButton);
        WaitUntil(() => verified.SplitButton.IsVisible);
        Click(verified.SplitButton);
        WaitUntil(() => verified.Panes.Children.Count == 2);
        Assert.False(window.IdentityPanel.IsVisible);
        Click(verified.SftpButton);
        WaitUntil(() => window.CurrentTerminal.Content is SftpTab);
        var separate = Assert.IsType<SftpTab>(window.CurrentTerminal.Content);
        WaitUntil(() => window.IdentityPanel.IsVisible);
        var trusted = trust.FindAsync(endpoint.Host, endpoint.Port, CancellationToken.None).GetAwaiter().GetResult().Value!;
        Assert.True(app.Services.GetRequiredService<IKnownHostCatalog>().ForgetAsync(trusted, CancellationToken.None).GetAwaiter().GetResult().Succeeded);
        Click(window.AcceptIdentityButton);
        WaitUntil(() => window.IdentityPanel.IsVisible && window.IdentityDetail.Text!.Contains(
            (string)Avalonia.Application.Current.Resources["TrustRecordChanged"]!));
        Assert.Equal(Avalonia.Application.Current.Resources["FirstFingerprint"], window.IdentityHeading.Text);
        Click(window.RejectIdentityButton);
        WaitUntil(() => separate.RetryButton.IsVisible);
        Assert.Null(trust.FindAsync(endpoint.Host, endpoint.Port, CancellationToken.None).GetAwaiter().GetResult().Value);
        Assert.Equal(2, verified.Panes.Children.Count);
        Click(separate.RetryButton);
        WaitUntil(() => window.IdentityPanel.IsVisible);
        Click(window.AcceptIdentityButton);
        WaitUntil(() => separate.Browser.IsVisible && separate.Browser.IsEnabled);
        CloseTab(window, separate);
        CloseTab(window, verified);
        WaitUntil(() => window.EmptyWorkspace.IsVisible);
    }

    private static string? ReviewDirectory => Environment.GetEnvironmentVariable("ATOMSSH_UI_REVIEW_DIR");

    private static void VerifyPrivateKeyLogin(HostLibraryWindow window, DirectoryInfo directory, IApplicationHost host)
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var phrase = Guid.NewGuid().ToString("N");
        var pem = key.ExportEncryptedPkcs8PrivateKeyPem(phrase, new System.Security.Cryptography.PbeParameters(
            System.Security.Cryptography.PbeEncryptionAlgorithm.Aes256Cbc, System.Security.Cryptography.HashAlgorithmName.SHA256, 10000));
        var fixture = directory.CreateSubdirectory("key-login");
        File.WriteAllText(Path.Combine(fixture.FullName, "authorized.pub"), key.ExportSubjectPublicKeyInfoPem());
        using var server = new LoopbackServer(fixture.FullName);
        GoTo(window, "Settings");
        window.TransferPreferences.FingerprintMode.SelectedIndex = 0;
        WaitUntil(() => window.TransferPreferences.IsEnabled);
        GoTo(window, "Keychain");
        var vault = window.Vault;
        Click(vault.NewCredentialButton);
        vault.CreateType.SelectedIndex = 0;
        vault.Label.Text = "Encrypted test key";
        vault.PasteKey.Text = pem;
        Assert.NotEqual(true, vault.Remember.IsChecked);
        var preview = vault.KeyForm.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Avalonia.Application.Current!.Resources["Preview"]));
        Click(preview);
        WaitUntil(() => vault.IsEnabled && vault.KeyInfo.Text == (string)Avalonia.Application.Current!.Resources["KeyPhraseRequired"]!);
        Assert.False(vault.ImportButton.IsEnabled);
        vault.Phrase.Text = "incorrect-test-value";
        Click(preview);
        WaitUntil(() => vault.IsEnabled && vault.KeyInfo.Text == (string)Avalonia.Application.Current!.Resources["IncorrectKeyPhrase"]!);
        Assert.False(vault.ImportButton.IsEnabled);
        vault.Phrase.Text = phrase;
        Click(preview);
        WaitUntil(() => vault.ImportButton.IsEnabled && vault.IsEnabled);
        Click(vault.ImportButton);
        WaitUntil(() => vault.IsEnabled && !vault.CredentialDrawer.IsVisible);
        var library = (HostLibraryViewModel)window.DataContext!;
        var credential = library.Credentials.Single(c => c.Name == "Encrypted test key");
        Assert.True(credential.RequiresPassphrase);
        GoTo(window, "NavHosts");
        Click(window.NewHostButton);
        window.HostNameInput.Text = "SSH key login";
        window.AddressInput.Text = "127.0.0.1";
        window.PortInput.Text = server.Port.ToString();
        window.UserInput.Text = "operator";
        window.CredentialInput.SelectedItem = credential;
        Click(window.SaveHostButton);
        WaitUntil(() => window.IsEnabled && window.Details.IsVisible && window.DetailName.Text == "SSH key login");
        Click(window.HostTerminalButton);
        WaitUntil(() => window.CurrentTerminal.Content is TerminalTab { TrustPanel.IsVisible: true });
        Assert.DoesNotContain(window.OwnedWindows, w => w.IsVisible);
        var terminal = (TerminalTab)window.CurrentTerminal.Content!;
        Click(terminal.ConfirmTrustButton);
        Control TerminalPrompt()
        {
            WaitUntil(() => terminal.ConnectionPrompt.IsVisible && terminal.ConnectionPrompt.Child is Control);
            Assert.DoesNotContain(window.OwnedWindows, w => w.IsVisible);
            return terminal.ConnectionPrompt.Child!;
        }
        Window Prompt()
        {
            WaitUntil(() => window.OwnedWindows.Any(w => w.IsVisible));
            return window.OwnedWindows.Single(w => w.IsVisible);
        }
        static T Part<T>(Control root, string name) where T : Control =>
            root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        void Enter(Control dialog, string value, bool remember)
        {
            var choice = Part<AtomUI.Desktop.Controls.CheckBox>(dialog, "RememberPassphrase");
            Assert.False(choice.IsChecked);
            choice.IsChecked = remember;
            Part<AtomUI.Desktop.Controls.LineEdit>(dialog, "SecretInput").Text = value;
            var accept = Part<Button>(dialog, "ConfirmSecret");
            WaitUntil(() => accept.IsEnabled);
            Click(accept);
            WaitUntil(() => dialog is Window modal ? !modal.IsVisible : terminal.ConnectionPrompt.Child != dialog);
        }
        try
        {
            Enter(TerminalPrompt(), "incorrect-test-value", true);
            var retry = TerminalPrompt();
            Assert.False(Part<AtomUI.Desktop.Controls.CheckBox>(retry, "RememberPassphrase").IsChecked);
            Assert.True(Part<TextBlock>(retry, "PassphraseError").IsVisible);
            Capture(window, "06-private-key-retry");
            Click(Part<Button>(retry, "CancelSecret"));
            WaitUntil(() => terminal.ReconnectButton.IsVisible);
            Assert.False(File.Exists(server.LoginLog));
            var backgroundLogin = Task.Run(async () =>
            {
                using var background = new BackgroundAuthentication();
                return await host.Services.GetRequiredService<AtomSSH.Application.Sessions.SessionAppService>()
                    .OpenTerminalAsync(terminal.Profile.Id, CancellationToken.None);
            });
            WaitUntil(() => backgroundLogin.IsCompleted);
            Assert.True(backgroundLogin.GetAwaiter().GetResult().Error?.RequiresPrivateKeyPassphrase);
            Assert.DoesNotContain(window.OwnedWindows, w => w.IsVisible);
            Assert.False(File.Exists(server.LoginLog));
            using (var attempt = new CancellationTokenSource())
            {
                var interrupted = Task.Run(() => host.Services.GetRequiredService<AtomSSH.Application.Sessions.SessionAppService>()
                    .OpenTerminalAsync(terminal.Profile.Id, attempt.Token));
                var pending = Prompt();
                attempt.Cancel();
                WaitUntil(() => !pending.IsVisible && interrupted.IsCompleted);
                Assert.Equal(Core.Results.SshErrorKind.Cancelled, interrupted.GetAwaiter().GetResult().Error?.Kind);
                Assert.False(File.Exists(server.LoginLog));
            }
            Click(terminal.ReconnectButton);
            Enter(TerminalPrompt(), phrase, false);
            WaitUntil(() => terminal.SplitButton.IsVisible);
            Assert.Single(File.ReadAllLines(server.LoginLog));
            var settings = host.Services.GetRequiredService<AtomSSH.Infrastructure.Configuration.AtomSshDataDirectory>();
            using var reopened = new AtomSSH.Infrastructure.Credentials.LocalCredentialStore(settings);
            var unsaved = reopened.ResolveAsync(credential.Ref, CancellationToken.None).GetAwaiter().GetResult();
            Assert.True(unsaved.Succeeded);
            Assert.Null(Assert.IsType<PrivateKeyCredentialMaterial>(unsaved.Value!.Material).Passphrase);
            unsaved.Value.DisposeAsync().GetAwaiter().GetResult();
            Click(terminal.SftpButton);
            WaitUntil(() => window.CurrentTerminal.Content is SftpTab);
            var sftp = (SftpTab)window.CurrentTerminal.Content!;
            var cancelled = Prompt();
            Click(Part<Button>(cancelled, "CancelSecret"));
            WaitUntil(() => sftp.RetryButton.IsVisible);
            Assert.Single(File.ReadAllLines(server.LoginLog));
            Assert.True(terminal.SessionId.HasValue);
            Click(sftp.RetryButton);
            Enter(Prompt(), phrase, true);
            WaitUntil(() => sftp.Browser.IsVisible && sftp.Browser.IsEnabled);
            Assert.Equal(2, File.ReadAllLines(server.LoginLog).Length);
            Assert.DoesNotContain(phrase, File.ReadAllText(settings.CredentialSecretsFile));
            Assert.DoesNotContain(phrase, File.ReadAllText(settings.CredentialMetadataFile));
            CloseTab(window, sftp);
            CloseTab(window, terminal);
            GoTo(window, "NavHosts");
            WaitUntil(() => window.CredentialState.Text == (string)Avalonia.Application.Current!.Resources["CredentialReady"]!);
            var reconnect = Task.Run(async () =>
            {
                await using var restarted = StartHost(directory.FullName);
                using var background = new BackgroundAuthentication();
                var sessions = restarted.Services.GetRequiredService<AtomSSH.Application.Sessions.SessionAppService>();
                var opened = await sessions.OpenTerminalAsync(terminal.Profile.Id, CancellationToken.None);
                Assert.True(opened.Succeeded, opened.Error?.Summary);
                await sessions.CloseAsync(opened.Value, CancellationToken.None);
                await restarted.StopAsync();
            });
            WaitUntil(() => reconnect.IsCompleted);
            reconnect.GetAwaiter().GetResult();
            Assert.Equal(3, File.ReadAllLines(server.LoginLog).Length);
            VerifyBatchConnections(window, directory, host, server, terminal.Profile, pem, phrase);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.Where(w => w.IsVisible).ToArray()) dialog.Close();
        }
    }

    private static void VerifyNewChannelPreferences(HostLibraryWindow window, TerminalTab terminal)
    {
        var first = Assert.Single(terminal.Targets).Channel;
        Assert.Equal(Core.Terminal.TerminalSettingSource.BuiltIn, first.Settings.Encoding.Source);
        Assert.Equal(Core.Terminal.TerminalSettingSource.Profile, first.Settings.FontSize.Source);
        Assert.Equal(16, first.Settings.FontSize.Value);
        GoTo(window, "Settings");
        var form = window.TransferPreferences;
        WaitUntil(() => form.IsEnabled && form.EncodingChoice.SelectedIndex >= 0);
        form.SizeChoice.Text = "20";
        form.ScrollChoice.Text = "97";
        form.EncodingChoice.SelectedItem = "iso-8859-1";
        WaitUntil(() => form.IsEnabled && HasSuccess(window, "SettingsSaved"));
        form.TerminalThemeChoice.SelectedIndex = 1;
        WaitUntil(() => form.IsEnabled && HasSuccess(window, "SettingsSaved"));
        GoTo(window, "Workbench");
        Click(terminal.SplitButton);
        WaitUntil(() => terminal.Panes.Children.Count == 2);
        var second = terminal.Targets.Last().Channel;
        Assert.Equal(first.SessionId, second.SessionId);
        Assert.Equal("utf-8", first.Settings.Encoding.Value);
        Assert.Equal("iso-8859-1", second.Settings.Encoding.Value);
        Assert.Equal(Core.Terminal.TerminalSettingSource.Global, second.Settings.Encoding.Source);
        Assert.Equal(first.Settings.FontSize, second.Settings.FontSize);
        Assert.Equal(second.Settings.Encoding.Value, terminal.EncodingValue.Text);
        var screens = terminal.Panes.GetVisualDescendants().OfType<VirtualTerminal.TerminalControl>().ToArray();
        Assert.Equal(2, screens.Length);
        Assert.All(screens, screen => Assert.True(new Avalonia.Media.Typeface(screen.TerminalFontFamily).GlyphTypeface.Metrics.IsFixedPitch));
        Assert.Equal(16, screens[1].TerminalFontSize);
        Assert.Equal(5000, screens[0].Options.ScrollbackMaxLines);
        Assert.Equal(97, screens[1].Options.ScrollbackMaxLines);
        Assert.Equal(97, screens[1].CurrentSession!.Buffer.ScrollbackMax);
        Assert.Equal(Avalonia.Media.Colors.White, ((Avalonia.Media.ISolidColorBrush)screens[1].Background!).Color);
        foreach (var screen in screens)
            screen.CurrentSession!.Write("term-test café\n"u8);
        static bool Contains(VirtualTerminal.TerminalControl screen, string text)
        {
            var buffer = screen.CurrentSession!.Buffer;
            lock (buffer.SyncRoot) return buffer.GetAllText().Contains(text, StringComparison.Ordinal);
        }
        WaitUntil(() => Contains(screens[0], "bytes=636166c3a9") && Contains(screens[1], "bytes=636166e9"));
        WaitUntil(() => screens.All(screen => Contains(screen, "received: term-test café")));
        static Button ActionButton(Control root, string key) => root.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, Avalonia.Application.Current!.Resources[key]));
        Click(ActionButton(terminal, "Snippets"));
        var snippets = window.SnippetLibrary;
        WaitUntil(() => snippets.IsVisible && snippets.IsEnabled && snippets.Targets.ItemCount == 2);
        snippets.Targets.SelectedIndex = 1;
        snippets.Body.Text = "term-test déjà\n";
        Click(ActionButton(snippets, "FillIn"));
        WaitUntil(() => snippets.PreviewPanel.IsVisible && snippets.IsEnabled);
        Click(ActionButton(snippets.PreviewPanel, "ConfirmAction"));
        WaitUntil(() => Contains(screens[1], "bytes=64e96ae0"));
        Assert.False(Contains(screens[0], "déjà"));
        GoTo(window, "Workbench");
    }

    private static void Capture(Window window, string name)
    {
        if (ReviewDirectory is not { Length: > 0 } directory) return;
        SaveImage(name);
        if (name is not ("01-terminal-workbench" or "02-host-manager" or "03-transfer-center" or "05-monitor" or "07-proxy" or "08-portforward")) return;
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        SaveImage(name + "-compact");
        window.Width = 1180;
        window.Height = 760;
        window.UpdateLayout();

        void SaveImage(string fileName)
        {
            var settle = Stopwatch.StartNew();
            while (settle.ElapsedMilliseconds < 250)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }
            window.UpdateLayout();
            var client = fileName is "04-settings-saved-message" or "06-private-key-retry" ? window : (Control)window.Content!;
            var size = PixelSize.FromSize(client.Bounds.Size, 1);
            Assert.True(size.Width > 0 && size.Height > 0);
            using var bitmap = new RenderTargetBitmap(size);
            bitmap.Render(client);
            Directory.CreateDirectory(directory);
            bitmap.Save(Path.Combine(directory, fileName + ".png"));
            if (window is HostLibraryWindow main && fileName is "02-host-manager" or "06-keychain-en-dark-compact"
                    or "02-host-manager-collapsed" or "06-keychain-en-dark-collapsed")
            {
                var sidebar = main.Sidebar;
                foreach (var scale in new[] { 1.0, 1.25 })
                {
                    using var rail = new RenderTargetBitmap(PixelSize.FromSize(sidebar.Bounds.Size, scale), new Vector(96 * scale, 96 * scale));
                    rail.Render(sidebar);
                    rail.Save(Path.Combine(directory, $"sidebar-{fileName}-{scale * 100:0}.png"));
                }
            }
            if (fileName == "03-transfer-center-compact")
            {
                var shell = (HostLibraryWindow)window;
                var files = (SftpTab)shell.CurrentTerminal.Content!;
                Assert.True(files.RemoteList.Bounds.Height >= 24,
                    $"Small SFTP browser {files.Bounds}, list {files.RemoteList.Bounds}, queue {shell.QueueDock.Bounds}, body {shell.WorkspaceBody.Bounds}");
            }
        }
    }

    private static void CloseTab(HostLibraryWindow window, Control tab)
    {
        var header = window.TerminalTabs.Children.OfType<Button>().Single(button => button.Tag == tab);
        var close = ((StackPanel)header.Content!).Children.OfType<Button>().Single();
        Click(close);
    }

    private static void PressFocused(Window window, Key key)
    {
        var target = Assert.IsAssignableFrom<InputElement>(window.FocusManager!.GetFocusedElement());
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
    }

    private static void SetSidebarCollapsed(HostLibraryWindow window, bool collapsed, string? recording = null)
    {
        Assert.NotEqual(collapsed, window.MainNavigation.IsInlineCollapsed);
        var selected = window.MainNavigation.SelectedItem;
        if (collapsed)
        {
            Assert.True(window.SidebarToggle.Focus(NavigationMethod.Tab));
            PressFocused(window, Key.Enter);
        }
        else
            ClickCenter(window, window.SidebarToggle);
        Assert.Equal(collapsed, window.MainNavigation.IsInlineCollapsed);
        Assert.Same(selected, window.MainNavigation.SelectedItem);
        TrackSidebarMotion(window, collapsed ? 160 : 52, collapsed ? 52 : 160, recording);
        var arrows = window.SidebarToggle.GetVisualDescendants();
        Assert.Equal(!collapsed, arrows.OfType<LeftOutlined>().Single().IsVisible);
        var expand = arrows.OfType<RightOutlined>().Single();
        Assert.Equal(collapsed, expand.IsVisible);
        Assert.Equal(collapsed ? 0 : 108, ((Control)window.SidebarTitle.Parent!).Bounds.Width);
        VerifyTip(window.SidebarToggle, Avalonia.Application.Current!.Resources[collapsed ? "ExpandSidebar" : "CollapseSidebar"]);
        var nodes = window.MainNavigation.Items.Cast<NavMenuNode>().ToArray();
        Assert.Equal(7, nodes.Length);
        Assert.Equal("Settings", nodes[^1].ItemKey?.Value);
        foreach (var row in window.MainNavigation.GetVisualDescendants().OfType<INavMenuItem>())
        {
            var anchor = (Control)row;
            Assert.Equal(row.Node!.Header, Avalonia.Automation.AutomationProperties.GetName(anchor));
            if (collapsed)
                VerifyTip(anchor, row.Node!.Header);
            else
            {
                Assert.Null(AtomToolTip.GetTip(anchor));
                Assert.False(AtomToolTip.GetIsOpen(anchor));
            }
        }
    }

    private static void VerifyTip(Control anchor, object? expectedText)
    {
        Assert.Null(ToolTip.GetTip(anchor));
        var tip = Assert.IsType<AtomToolTip>(AtomToolTip.GetTip(anchor));
        var label = Assert.IsType<AtomTextBlock>(tip.Content);
        Assert.Equal(expectedText, label.Text);
        Assert.Equal(12, label.FontSize);
        Assert.Equal(Avalonia.Media.TextWrapping.NoWrap, label.TextWrapping);
        Assert.Equal(350, AtomToolTip.GetShowDelay(anchor));
        Assert.Equal(6, AtomToolTip.GetMarginToAnchor(anchor));
        Assert.Equal(PlacementMode.Right, AtomToolTip.GetPlacement(anchor));
        Assert.True(AtomToolTip.GetIsArrowVisible(anchor) && AtomToolTip.GetIsPointAtCenter(anchor));
    }

    private static void VerifySidebarHoverAndExpand(HostLibraryWindow window, string? screenshot = null, string? recording = null)
    {
        var rows = window.MainNavigation.GetVisualDescendants().OfType<INavMenuItem>().ToArray();
        Control Row(string key) => (Control)rows.Single(row => row.Node!.ItemKey!.Value == key);
        var last = Row("Settings");
        if (Environment.GetEnvironmentVariable("ATOMSSH_NATIVE_UI_TEST") == "1")
        {
            // Render the native popup independently of the desktop user's mouse position.
            if (screenshot != null) WaitForMessageExpiry(window);
            AtomToolTip.SetIsOpen(last, true);
            Assert.True(AtomToolTip.GetIsOpen(last));
            if (screenshot != null) CaptureSidebarTip(window, last, screenshot);
            SetSidebarCollapsed(window, false, recording);
            Assert.False(AtomToolTip.GetIsOpen(last));
            return;
        }
        void MoveTo(Control control)
        {
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var point = control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
            window.MouseMove(point);
            Dispatcher.UIThread.RunJobs();
        }
        static void WaitForTip(Control anchor, bool open)
        {
            if (AtomToolTip.GetIsOpen(anchor) != open)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                using var poll = DispatcherTimer.Run(() =>
                {
                    if (AtomToolTip.GetIsOpen(anchor) != open) return true;
                    deadline.Cancel();
                    return false;
                }, TimeSpan.FromMilliseconds(15));
                Dispatcher.UIThread.MainLoop(deadline.Token);
            }
            Assert.Equal(open, AtomToolTip.GetIsOpen(anchor));
        }
        var first = Row("Workbench");
        var second = Row("NavHosts");
        MoveTo(first);
        MoveTo(second);
        Assert.False(AtomToolTip.GetIsOpen(first) || AtomToolTip.GetIsOpen(second));
        WaitForTip(second, true);
        Assert.False(AtomToolTip.GetIsOpen(first));
        MoveTo(last);
        WaitForTip(second, false);
        Assert.False(AtomToolTip.GetIsOpen(last));
        WaitForTip(last, true);
        MoveTo(window.SidebarToggle);
        WaitForTip(last, false);
        WaitForTip(window.SidebarToggle, true);
        MoveTo(last);
        WaitForTip(last, true);
        var resources = Avalonia.Application.Current!.Resources;
        var original = resources["Settings"];
        var visibleLabel = (AtomTextBlock)((AtomToolTip)AtomToolTip.GetTip(last)!).Content!;
        try
        {
            resources["Settings"] = Equals(original, "Settings") ? "设置" : "Settings";
            Dispatcher.UIThread.RunJobs();
            Assert.True(AtomToolTip.GetIsOpen(last));
            Assert.Equal(resources["Settings"], visibleLabel.Text);
        }
        finally
        {
            resources["Settings"] = original;
        }
        SetSidebarCollapsed(window, false, recording);
        Assert.False(AtomToolTip.GetIsOpen(last));
        MoveTo(window.SidebarToggle);
        WaitForTip(window.SidebarToggle, true);
        MoveTo(last);
        WaitForTip(window.SidebarToggle, false);
        Assert.False(AtomToolTip.GetIsOpen(last));
    }

    private static void CaptureSidebarTip(HostLibraryWindow window, Control anchor, string name)
    {
        var tip = Assert.IsType<AtomToolTip>(AtomToolTip.GetTip(anchor));
        WaitUntil(() => tip.Bounds.Width > 0 && tip.GetPresentationSource() != null);
        using (var openingMotion = new CancellationTokenSource(TimeSpan.FromMilliseconds(450)))
            Dispatcher.UIThread.MainLoop(openingMotion.Token);
        Assert.True(AtomToolTip.GetIsOpen(anchor));
        var label = (AtomTextBlock)tip.Content!;
        var textCenter = window.PointToClient(label.PointToScreen(new Rect(label.Bounds.Size).Center));
        var rowEdge = anchor.TranslatePoint(new Point(anchor.Bounds.Width, anchor.Bounds.Height / 2), window)!.Value;
        Assert.True(textCenter.X > rowEdge.X && Math.Abs(textCenter.Y - rowEdge.Y) <= 3,
            $"Tooltip text center {textCenter}, row edge {rowEdge}");
        var popup = TopLevel.GetTopLevel(tip)!;
        var size = PixelSize.FromSize(window.Bounds.Size, 1);
        using var bitmap = new RenderTargetBitmap(size);
        bitmap.Render(window);
        if (popup != window)
        {
            using var bubble = new RenderTargetBitmap(PixelSize.FromSize(popup.Bounds.Size, 1));
            bubble.Render(popup);
            var position = window.PointToClient(popup.PointToScreen(default));
            using var context = bitmap.CreateDrawingContext(clear: false);
            context.DrawImage(bubble, new Rect(position, popup.Bounds.Size));
        }
        bitmap.Save(Path.Combine(ReviewDirectory!, name + ".png"));
    }

    private static void VerifySidebarReversal(HostLibraryWindow window, bool record = false)
    {
        Click(window.SidebarToggle);
        var midpoint = TrackSidebarMotion(window, 160, 110, record ? "03-reverse-start" : null);
        Assert.InRange(midpoint, 53, 110);
        Click(window.SidebarToggle);
        window.UpdateLayout();
        Assert.InRange(Math.Abs(CheckSidebarFrame(window) - midpoint), 0, 1);
        TrackSidebarMotion(window, midpoint, 160, record ? "04-reverse-finish" : null);
    }

    private static double TrackSidebarMotion(HostLibraryWindow window, double start, double target, string? recording)
    {
        var previous = start;
        var frame = 0;
        WaitUntil(() =>
        {
            if (Environment.GetEnvironmentVariable("ATOMSSH_NATIVE_UI_TEST") != "1")
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            window.UpdateLayout();
            var width = CheckSidebarFrame(window);
            Assert.True(target < start ? width <= previous : width >= previous, $"Sidebar moved from {previous} to {width}");
            if (recording != null && (frame == 0 || width != previous))
                SaveSidebarFrame(window, recording, frame++, width);
            previous = width;
            return target < start ? width <= target : width >= target;
        }, "sidebar motion");
        return previous;
    }

    private static void SaveSidebarFrame(HostLibraryWindow window, string recording, int frame, double width)
    {
        foreach (var scale in new[] { 1.0, 1.25 })
        {
            var directory = Path.Combine(ReviewDirectory!, $"motion-{scale * 100:0}");
            Directory.CreateDirectory(directory);
            var client = (Control)window.Content!;
            var size = new Size(300, client.Bounds.Height);
            using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(size, scale), new Vector(96 * scale, 96 * scale));
            bitmap.Render(client);
            bitmap.Save(Path.Combine(directory, $"{recording}-{frame:D3}-{width:000}.png"));
        }
    }

    private static double CheckSidebarFrame(HostLibraryWindow window)
    {
        var width = window.Sidebar.Bounds.Width;
        Assert.InRange(width, 52, 160);
        Assert.Equal(width, window.MainNavigation.Bounds.Width, 6);
        Assert.Equal(width, window.SidebarDivider.Bounds.Right, 6);
        if (window.LibraryPane.IsVisible)
            Assert.Equal(width + window.LibraryPane.Margin.Left, window.LibraryPane.TranslatePoint(default, window.MainPane)!.Value.X, 6);
        var icons = window.MainNavigation.Items.Cast<NavMenuNode>().Select(node => (Control)node.Icon!);
        var labels = window.MainNavigation.GetVisualDescendants().OfType<ContentPresenter>()
            .Where(presenter => presenter.Name == "ItemTextPresenter").ToArray();
        Assert.Equal(7, labels.Length);
        foreach (var label in labels)
        {
            Assert.True(label.IsVisible && label.ClipToBounds);
            Assert.Equal(Avalonia.Media.TextWrapping.NoWrap, label.TextWrapping);
            var origin = label.TranslatePoint(default, window.Sidebar)!.Value;
            Assert.InRange(Math.Abs(origin.X - 42), 0, 0.8);
            Assert.InRange(Math.Abs(label.Bounds.Width - (width - 52)), 0, 1);
        }
        var arrow = window.SidebarToggle.GetVisualDescendants().OfType<AtomUI.Controls.Icon>().Single(icon => icon.IsVisible);
        foreach (var visual in icons.Append(window.SidebarLogo).Append(arrow))
        {
            var center = visual.TranslatePoint(new Rect(visual.Bounds.Size).Center, window.Sidebar);
            Assert.True(center.HasValue && Math.Abs(center.Value.X - 26) <= 0.8, $"{visual.GetType().Name} center {center} at width {width}");
        }
        return width;
    }

    private static void GoTo(HostLibraryWindow window, string key)
    {
        ClickMenuItem(window, window.MainNavigation, key);
        Control page = key switch
        {
            "NavHosts" => window.LibraryPane, "Workbench" => window.Workbench,
            "Monitoring" => window.MonitorDashboard, "Keychain" => window.KeychainPane,
            "NavProxy" => window.NetworkRoutes, "Forwards" => window.ForwardPage,
            "Settings" => window.TransferPreferences, _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        WaitUntil(() => window.PageOutlet.Content == page && page.IsVisible, key);
        window.UpdateLayout();
    }

    private static void VerifyLogPickerLayout(AtomSSH.Desktop.Settings.TransferSettingsPane settings)
    {
        Assert.True(settings.LogPath.IsReadOnly);
        var path = settings.LogPath.Bounds;
        var button = settings.ChangeLogDirectory.Bounds;
        Assert.True(path.Width > 0 && button.Width > 0 && path.Right < button.Left);
        Assert.InRange(Math.Abs(path.Center.Y - button.Center.Y), 0, 1);
    }

    private static void VerifySettingsNavigation(HostLibraryWindow window)
    {
        var settings = window.TransferPreferences;
        var menu = settings.SectionNavigation;
        var form = settings.SectionScroll;
        WaitUntil(() => settings.IsEnabled && form.Viewport.Height > 0);
        if (Environment.GetEnvironmentVariable("ATOMSSH_NATIVE_UI_TEST") != "1")
            menu.IsMotionEnabled = false;
        Assert.False(settings.TrayButton.IsVisible);
        VerifyLogPickerLayout(settings);
        ClickMenuItem(window, menu, "KnownHostsSection");
        WaitUntil(() => Math.Abs(form.Offset.Y - settings.KnownHostsSection.Bounds.Top) <= 1);
        Assert.Equal("KnownHostsSection", menu.SelectedItem?.ItemKey?.Value);
        ClickMenuItem(window, menu, "AboutSection");
        WaitUntil(() => Math.Abs(form.Offset.Y - settings.AboutSection.Bounds.Top) <= 1);
        Assert.Equal("AboutSection", menu.SelectedItem?.ItemKey?.Value);
        form.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.PageUp });
        form.Offset = new Vector(0, settings.TerminalSection.Bounds.Top + 10);
        window.UpdateLayout();
        WaitUntil(() => menu.SelectedItem?.ItemKey?.Value == "TerminalSection");
        form.ScrollToHome();
        window.UpdateLayout();
        WaitUntil(() => menu.SelectedItem?.ItemKey?.Value == "GeneralSection");
        Assert.Equal("Settings", window.MainNavigation.SelectedItem?.ItemKey?.Value);
    }

    private static void ClickMenuItem(HostLibraryWindow window, AtomUI.Desktop.Controls.NavMenu menu, string key)
    {
        var node = menu.Items.OfType<NavMenuNode>().Single(n => n.ItemKey?.Value == key);
        window.UpdateLayout();
        var row = menu.GetVisualDescendants().OfType<INavMenuItem>()
            .Single(item => item.Node == node);
        ClickCenter(window, (Control)row);
        Assert.Same(node, menu.SelectedItem);
    }

    private static void ClickCenter(Window window, Control control)
    {
        Point point = default;
        InputElement? hit = null;
        WaitUntil(() =>
        {
            window.UpdateLayout();
            if (Environment.GetEnvironmentVariable("ATOMSSH_NATIVE_UI_TEST") != "1")
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
            hit = window.InputHitTest(point) as InputElement;
            return hit == control || hit?.GetVisualAncestors().Contains(control) == true;
        }, $"pointer target for {control}");
        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var released = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased);
        hit!.RaiseEvent(new PointerPressedEventArgs(hit, pointer, window, point, 0, pressed, KeyModifiers.None));
        hit.RaiseEvent(new PointerReleasedEventArgs(hit, pointer, window, point, 1, released, KeyModifiers.None, MouseButton.Left));
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static IEnumerable<MessageCard> ActiveMessages(Window window) =>
        window.GetVisualDescendants().OfType<MessageCard>().Where(card => !card.IsClosing && !card.IsClosed);

    private static void WaitForMessageExpiry(Window window)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var poll = DispatcherTimer.Run(() =>
        {
            if (window.GetVisualDescendants().OfType<MessageCard>().Any()) return true;
            timeout.Cancel();
            return false;
        }, TimeSpan.FromMilliseconds(50));
        Dispatcher.UIThread.MainLoop(timeout.Token);
        Assert.Empty(window.GetVisualDescendants().OfType<MessageCard>());
    }

    private static bool HasSuccess(Window window, string key) =>
        ActiveMessages(window).Any(card => card.MessageType == MessageType.Success &&
            Equals(card.Message, Avalonia.Application.Current!.Resources[key]));

    private static void SeedCatalog(IApplicationHost host, CredentialMetadata credential)
    {
        var stored = host.Services.GetRequiredService<ICredentialStore>()
            .SaveAsync(credential, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(stored.Succeeded);
    }

    private static void VerifyStoredPassword(IApplicationHost host, CredentialMetadata credential, string expected = "local-test-only")
    {
        var resolved = host.Services.GetRequiredService<ICredentialResolver>()
            .ResolveAsync(credential.Ref, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(resolved.Succeeded);
        var lease = resolved.Value!;
        try
        {
            Assert.Equal(expected, Assert.IsType<PasswordCredentialMaterial>(lease.Material).Password);
        }
        finally
        {
            lease.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CloseAndStop(Window window, IApplicationHost host)
    {
        window.Close();
        if (window is HostLibraryWindow shell)
        {
            WaitUntil(() => !window.IsVisible || shell.ExitPanel.IsVisible);
            if (shell.ExitPanel.IsVisible)
            {
                var exit = shell.ExitPanel.GetVisualDescendants().OfType<Button>().Single(b => b != shell.KeepWorkingButton);
                Click(exit);
            }
        }
        WaitUntil(() => !window.IsVisible);
        if (window is HostLibraryWindow closed)
        {
            var cleanup = closed.WindowCleanup;
            WaitUntil(() => cleanup.IsCompleted);
            cleanup.GetAwaiter().GetResult();
        }
        var stopped = host.StopAsync();
        WaitUntil(() => stopped.IsCompleted);
        stopped.GetAwaiter().GetResult();
    }

    private static void WaitUntil(Func<bool> condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? description = null)
    {
        var timer = Stopwatch.StartNew();
        while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(10))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
        Assert.True(condition(), "The desktop did not reach " + description);
    }
}
