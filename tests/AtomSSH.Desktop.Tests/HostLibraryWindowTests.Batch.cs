using AtomSSH.Application.Credentials;
using AtomSSH.Application.Profiles;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Desktop.Hosts;
using AtomSSH.Desktop.Terminal;
using AtomUI.City.Core.Hosting;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using VirtualTerminal;

namespace AtomSSH.Desktop.Tests;

public sealed partial class HostLibraryWindowTests
{
    private static void VerifyBatchConnections(HostLibraryWindow window, DirectoryInfo directory, IApplicationHost host,
        LoopbackServer server, SshProfile ready, string pem, string phrase)
    {
        using var unknownServer = new LoopbackServer(directory.CreateSubdirectory("batch-unknown").FullName);
        var token = CancellationToken.None;
        var credentials = host.Services.GetRequiredService<CredentialAppService>();
        var profiles = host.Services.GetRequiredService<ProfileAppService>();
        var key = credentials.ImportPrivateKeyAsync("Batch private key", pem, null, token, requiresPassphrase: true)
            .GetAwaiter().GetResult().Value!;
        var password = credentials.CreatePasswordAsync("Batch password", "loopback-test-only", token).GetAwaiter().GetResult().Value!;
        var waiting = ready with { Id = SshProfileId.New(), Name = "Batch 1", CredentialRef = key.Ref };
        var otherKey = waiting with { Id = SshProfileId.New(), Name = "Batch 2" };
        var automatic = ready with { Id = SshProfileId.New(), Name = "Batch 3", AuthMethod = SshAuthMethod.Password, CredentialRef = password.Ref };
        var unknown = automatic with { Id = SshProfileId.New(), Name = "Batch 4", Endpoint = new(new("127.0.0.1"), unknownServer.Port) };
        foreach (var profile in new[] { waiting, otherKey, automatic, unknown })
            Assert.True(profiles.SaveAsync(profile, token).GetAwaiter().GetResult().Succeeded);

        var model = (HostLibraryViewModel)window.DataContext!;
        var load = model.LoadAsync(token);
        WaitUntil(() => load.IsCompleted);
        Assert.True(load.Result.Succeeded);
        TerminalTab[] Tabs() => window.TerminalTabs.Children.OfType<Button>().Select(button => (TerminalTab)button.Tag!).ToArray();
        TerminalTab Find(SshProfile profile) => Tabs().Single(tab => tab.Profile.Id == profile.Id);
        TextBlock StatusOf(TerminalTab tab)
        {
            var header = window.TerminalTabs.Children.OfType<Button>().Single(button => button.Tag == tab);
            return ((StackPanel)header.Content!).Children.OfType<TextBlock>().Single(label => label.Name == "TabStatus");
        }
        void Select(TerminalTab tab)
        {
            Click(window.TerminalTabs.Children.OfType<Button>().Single(button => button.Tag == tab));
            WaitUntil(() => window.CurrentTerminal.Content == tab && tab.IsEffectivelyVisible && TopLevel.GetTopLevel(tab) == window);
            window.UpdateLayout();
        }
        T PromptControl<T>(TerminalTab tab, string name) where T : Control
        {
            var body = Assert.IsAssignableFrom<Control>(tab.ConnectionPrompt.Child);
            var control = body.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            WaitUntil(() =>
            {
                window.UpdateLayout();
                return TopLevel.GetTopLevel(control) == window && control.IsEffectivelyVisible && control.Bounds.Width > 0;
            }, $"visible {name} in {tab.Profile.Name}");
            return control;
        }
        TerminalTab Card(SshProfile profile)
        {
            GoTo(window, "NavHosts");
            var open = window.LibraryPane.GetVisualDescendants().OfType<Button>().Single(button =>
                button.DataContext is HostLibraryViewModel.HostCard row && row.Host.Id == profile.Id &&
                Equals(button.Content, Avalonia.Application.Current!.Resources["CardTerminal"]));
            Click(open);
            WaitUntil(() => Tabs().Any(tab => tab.Profile.Id == profile.Id));
            return Find(profile);
        }
        var selected = new[] { ready.Id, waiting.Id, otherKey.Id, automatic.Id, unknown.Id };
        void Batch(params SshProfileId[] targets)
        {
            GoTo(window, "NavHosts");
            Click(window.MoreHostButton);
            window.BatchHostsMenuItem.RaiseEvent(new RoutedEventArgs(AtomUI.Desktop.Controls.MenuItem.ClickEvent));
            window.HostActionsMenu.Close();
            foreach (var choice in window.BatchHosts.Children.OfType<AtomUI.Desktop.Controls.CheckBox>())
                choice.IsChecked = targets.Contains(((SshProfile)choice.Tag!).Id);
            var last = (SshProfile)window.BatchHosts.Children.OfType<AtomUI.Desktop.Controls.CheckBox>().Last(choice => choice.IsChecked == true).Tag!;
            Click(window.Batch.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Avalonia.Application.Current!.Resources["OpenSelected"])));
            WaitUntil(() => window.PageOutlet.Content == window.Workbench && window.Workbench.IsEffectivelyVisible
                && Tabs().Length == selected.Length && window.CurrentTerminal.Content is TerminalTab active && active.Profile.Id == last.Id);
        }
        var baseline = File.ReadAllLines(server.LoginLog).Length;
        var existing = Card(ready);
        WaitUntil(() => existing.SplitButton.IsVisible);
        var session = existing.SessionId;
        var activeScreen = existing.Panes.GetVisualDescendants().OfType<TerminalControl>().Single();
        var pending = Card(waiting);
        WaitUntil(() => pending.ConnectionPrompt.IsVisible);
        var pendingBody = pending.ConnectionPrompt.Child;
        Batch(selected);
        var second = Find(otherKey);
        var online = Find(automatic);
        var identity = Find(unknown);
        WaitUntil(() => second.ConnectionPrompt.IsVisible && identity.TrustPanel.IsVisible && online.SplitButton.IsVisible);
        Assert.Same(pendingBody, pending.ConnectionPrompt.Child);
        Assert.False(window.IdentityPanel.IsVisible);
        Assert.DoesNotContain(window.OwnedWindows, modal => modal.IsVisible);
        Assert.False(File.Exists(unknownServer.LoginLog));
        var secondBody = second.ConnectionPrompt.Child;
        Assert.NotSame(pendingBody, secondBody);
        foreach (var tab in new[] { pending, second, identity })
            Assert.Equal(Avalonia.Application.Current!.Resources["TabNeedsInput"], StatusOf(tab).Text);
        Assert.False(StatusOf(online).IsVisible);
        Batch(selected);
        Assert.Same(secondBody, second.ConnectionPrompt.Child);
        Assert.Same(existing, Find(ready));
        Assert.Same(pending, Find(waiting));
        Assert.Equal(baseline + 2, File.ReadAllLines(server.LoginLog).Length);

        Select(identity);
        Click(identity.CancelTrustButton);
        WaitUntil(() => !identity.TrustPanel.IsVisible && identity.ReconnectButton.IsVisible);
        Assert.False(File.Exists(unknownServer.LoginLog));
        Select(second);
        ClickCenter(window, PromptControl<Button>(second, "CancelSecret"));
        WaitUntil(() => second.ReconnectButton.IsVisible);
        Assert.Equal(Avalonia.Application.Current!.Resources["TabDisconnected"], StatusOf(second).Text);
        Select(pending);
        var editor = PromptControl<AtomUI.Desktop.Controls.LineEdit>(pending, "SecretInput");
        editor.Text = phrase;
        var accept = PromptControl<Button>(pending, "ConfirmSecret");
        WaitUntil(() => accept.IsEnabled);
        Click(accept);
        WaitUntil(() => pending.SplitButton.IsVisible);
        Assert.Equal(baseline + 3, File.ReadAllLines(server.LoginLog).Length);
        Select(identity);
        Click(identity.ReconnectButton);
        WaitUntil(() => identity.TrustPanel.IsVisible);
        Click(identity.ConfirmTrustButton);
        WaitUntil(() => identity.SplitButton.IsVisible);
        Assert.Single(File.ReadAllLines(unknownServer.LoginLog));
        Assert.Equal(session, existing.SessionId);

        Select(existing);
        WaitUntil(() => activeScreen == window.FocusManager!.GetFocusedElement());
        activeScreen.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "term-test batch-focus" });
        PressFocused(window, Key.Enter);
        static bool Received(TerminalControl screen)
        {
            var buffer = screen.CurrentSession!.Buffer;
            lock (buffer.SyncRoot) return buffer.GetAllText().Contains("received: term-test batch-focus", StringComparison.Ordinal);
        }
        WaitUntil(() => Received(activeScreen), "focused terminal received its own input");
        foreach (var tab in new[] { pending, online, identity })
        {
            Select(tab);
            Assert.False(Received(tab.Panes.GetVisualDescendants().OfType<TerminalControl>().Single()));
        }

        GoTo(window, "Settings");
        window.TransferPreferences.FingerprintMode.SelectedIndex = 1;
        WaitUntil(() => window.TransferPreferences.IsEnabled && HasSuccess(window, "SettingsSaved"));
        GoTo(window, "Workbench");
        foreach (var tab in new[] { online, identity })
        {
            Select(tab);
            Click(tab.DisconnectButton);
            WaitUntil(() => tab.ReconnectButton.IsVisible && tab.SessionId is null);
        }
        Batch(online.Profile.Id, identity.Profile.Id);
        WaitUntil(() => online.TrustPanel.IsVisible && identity.TrustPanel.IsVisible);
        Assert.False(window.IdentityPanel.IsVisible);
        Assert.Equal(Avalonia.Application.Current.Resources["TabNeedsInput"], StatusOf(online).Text);
        Assert.Equal(Avalonia.Application.Current.Resources["TabNeedsInput"], StatusOf(identity).Text);
        Assert.Single(File.ReadAllLines(unknownServer.LoginLog));
        Capture(window, "01-batch-confirmation");
        Select(online);
        Click(online.ConfirmTrustButton);
        WaitUntil(() => online.SplitButton.IsVisible);
        Assert.True(identity.TrustPanel.IsVisible);
        Assert.Equal(baseline + 4, File.ReadAllLines(server.LoginLog).Length);
        Select(identity);
        Click(identity.CancelTrustButton);
        WaitUntil(() => !identity.TrustPanel.IsVisible && StatusOf(identity).Text == Avalonia.Application.Current.Resources["TabDisconnected"] as string);
        Assert.Single(File.ReadAllLines(unknownServer.LoginLog));
        Assert.Equal(session, existing.SessionId);
        foreach (var tab in Tabs()) CloseTab(window, tab);
        WaitUntil(() => Tabs().Length == 0);
    }
}
