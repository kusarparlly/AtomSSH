using AtomSSH.Core.Credentials;
using AtomSSH.Core.Ports;
using AtomSSH.Desktop.Terminal;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Button = AtomUI.Desktop.Controls.Button;

namespace AtomSSH.Desktop.Hosts;

internal sealed class DesktopSecretInteraction : IVaultInteraction, IPrivateKeyInteraction, AtomSSH.Core.Network.IConnectionRouteChoice
{
    private HostLibraryWindow? _owner;
    private IVaultAccess? _vault;
    private readonly SemaphoreSlim _dialog = new(1);
    internal void Attach(HostLibraryWindow owner, IVaultAccess vault)
    {
        _owner = owner; _vault = vault;
        owner.Closed += (_, _) => { if (_owner == owner) _owner = null; };
    }
    private static string T(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    public async Task<bool> RequestUnlockAsync(CancellationToken token)
    {
        var tab = TabConnectionPrompt.Current;
        await _dialog.WaitAsync(token).ConfigureAwait(false);
        try
        {
            while (_vault?.Locked == true && _owner is not null)
            {
                var password = await Dispatcher.UIThread.InvokeAsync(() => PromptAsync(tab, T("UnlockVault"), token, (input, _) => input));
                if (password is null) return false;
                var result = await Task.Run(() => _vault.Unlock(password), token).ConfigureAwait(false);
                if (result.Succeeded) return true;
            }
            return _vault is { Locked: false };
        }
        finally { _dialog.Release(); }
    }
    public async Task<PrivateKeyPassphrase?> RequestPassphraseAsync(string host, bool previousPhraseRejected, CancellationToken token)
    {
        var tab = TabConnectionPrompt.Current;
        Task<PrivateKeyPassphrase?> Prompt() => PromptAsync(tab, T("KeyPassphrase") + " · " + host, token,
            (value, remember) => new PrivateKeyPassphrase(value, remember), offerToRemember: true, previousPhraseRejected);
        if (tab is not null) return await Dispatcher.UIThread.InvokeAsync(Prompt);
        await _dialog.WaitAsync(token).ConfigureAwait(false);
        try { return await Dispatcher.UIThread.InvokeAsync(Prompt); }
        finally { _dialog.Release(); }
    }
    public async Task<AtomSSH.Core.Network.ConnectionRoute?> ChooseAsync(IReadOnlyList<AtomSSH.Core.Network.ConnectionRoute> routes, CancellationToken token)
    {
        var tab = TabConnectionPrompt.Current;
        return await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (_owner is not { } owner || token.IsCancellationRequested) return null;
            var list = new AtomUI.Desktop.Controls.ComboBox { ItemsSource = routes.Select(route => string.Join(" → ", route.JumpHosts.Select(h => h.Endpoint.Host.Value).Append(route.Target.Host.Value))).ToArray(), SelectedIndex = 0 };
            var ok = new Button { Content = T("ConfirmAction") };
            var cancel = new Button { Content = T("Cancel") };
            var body = new StackPanel { Margin = new Avalonia.Thickness(14), Spacing = 8, Children = { list, ok, cancel } };
            if (tab is not null)
            {
                body.Children.Insert(0, new TextBlock { Text = T("ChooseRoute") });
                return await TabConnectionPrompt.ShowAsync(tab, body, ok, cancel,
                    () => routes.ElementAtOrDefault(list.SelectedIndex), null, token, list);
            }
            var dialog = new AtomUI.Desktop.Controls.Window
            {
                Width = 420,
                SizeToContent = SizeToContent.Height,
                Title = T("ChooseRoute"),
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = body
            };
            ok.Click += (_, _) => dialog.Close(routes.ElementAtOrDefault(list.SelectedIndex));
            cancel.Click += (_, _) => dialog.Close();
            using var registration = token.Register(() => Dispatcher.UIThread.Post(() => { if (dialog.IsVisible) dialog.Close(); }));
            return await dialog.ShowDialog<AtomSSH.Core.Network.ConnectionRoute?>(owner);
        });
    }
    private async Task<TResult?> PromptAsync<TResult>(TerminalTab? tab, string title, CancellationToken token, Func<string, bool, TResult> submit,
        bool offerToRemember = false, bool previousPhraseRejected = false) where TResult : class
    {
        if (_owner is not { } owner || token.IsCancellationRequested) return null;
        var label = T(offerToRemember ? "KeyPassphrase" : "VaultPassword");
        var input = new AtomUI.Desktop.Controls.LineEdit { Name = "SecretInput", PasswordChar = '●' };
        Avalonia.Automation.AutomationProperties.SetName(input, label);
        var accept = new Button { Name = "ConfirmSecret", Content = T("ConfirmAction"), IsDefault = tab is null, IsEnabled = false,
            ButtonType = AtomUI.Desktop.Controls.ButtonType.Primary };
        var cancel = new Button { Name = "CancelSecret", Content = T("Cancel"), IsCancel = tab is null };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, accept } };
        var body = new StackPanel { Margin = new Avalonia.Thickness(18), Spacing = 10, Children = { new TextBlock { Text = tab is null ? label : title }, input } };
        if (previousPhraseRejected) body.Children.Add(new TextBlock { Name = "PassphraseError", Text = T("IncorrectKeyPhrase"), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        var remember = new AtomUI.Desktop.Controls.CheckBox { Name = "RememberPassphrase", Content = T("RememberPhrase"), IsChecked = false };
        if (offerToRemember) body.Children.Add(remember);
        body.Children.Add(buttons);
        input.TextChanged += (_, _) => accept.IsEnabled = !string.IsNullOrEmpty(input.Text);
        if (tab is not null)
        {
            try { return await TabConnectionPrompt.ShowAsync<TResult?>(tab, body, accept, cancel,
                () => submit(input.Text!, remember.IsChecked == true), null, token, input); }
            finally { input.Text = null; }
        }
        var window = new AtomUI.Desktop.Controls.Window
        {
            Title = title,
            MinWidth = 360, Width = 420, MinHeight = 0, CanResize = false,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = body
        };
        accept.Click += (_, _) => { if (!string.IsNullOrEmpty(input.Text)) window.Close(submit(input.Text, remember.IsChecked == true)); };
        cancel.Click += (_, _) => window.Close();
        window.Opened += (_, _) => input.Focus();
        using var registration = token.Register(() => Dispatcher.UIThread.Post(() => { if (window.IsVisible) window.Close(); }));
        try { return await window.ShowDialog<TResult?>(owner); }
        finally { input.Text = null; }
    }
}
