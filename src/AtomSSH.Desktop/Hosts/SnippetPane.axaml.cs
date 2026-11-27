using AtomSSH.Application.CommandSnippets;
using AtomSSH.Core.CommandSnippets;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Desktop.Terminal;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AtomSSH.Desktop.Hosts;

public partial class SnippetPane : UserControl
{
    private CommandSnippetAppService _service = null!;
    private CancellationToken _token;
    private CommandSnippet[] _rows = [];
    private CommandSnippet? _editing;
    private TerminalTab.Target[] _targets = [];
    private (TerminalTab.Target Target, string Text, bool Execute)? _pending;
    public SnippetPane() => InitializeComponent();
    internal void Bind(CommandSnippetAppService service, CancellationToken token) => (_service, _token) = (service, token);
    private static string T(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    internal async Task<bool> OpenAsync(IEnumerable<TerminalTab> terminals, TerminalChannelId? preferred, string? selection)
    {
        if (!IsEnabled || !await Refresh()) return false;
        _pending = null; PreviewPanel.IsVisible = false;
        _targets = terminals.SelectMany(t => t.Targets).ToArray();
        Targets.ItemsSource = _targets.Select(t => t.Label).ToArray();
        Targets.SelectedIndex = Array.FindIndex(_targets, t => t.Channel.Id == preferred);
        if (Targets.SelectedIndex < 0 && _targets.Length == 1) Targets.SelectedIndex = 0;
        Edit(null);
        Body.Text = selection;
        return true;
    }
    private async Task<bool> Refresh()
    {
        var result = await _service.ListAsync(_token);
        if (!result.Succeeded) { Feedback.Text = result.Error!.Summary; return false; }
        _rows = result.Value!.ToArray(); Saved.ItemsSource = _rows.Select(r => string.IsNullOrEmpty(r.Group) ? r.Name : r.Group + " / " + r.Name).ToArray();
        return true;
    }
    private void Selected(object? sender, SelectionChangedEventArgs e) => Edit(_rows.ElementAtOrDefault(Saved.SelectedIndex));
    private void Edit(CommandSnippet? row)
    {
        _editing = row; ConfirmBeforeSend.IsChecked = row?.ConfirmBeforeSend == true; Label.Text = row?.Name; Category.Text = row?.Group; Body.Text = row?.CommandText;
        _pending = null; PreviewPanel.IsVisible = false;
    }
    private void New(object? sender, RoutedEventArgs e) { Saved.SelectedIndex = -1; Edit(null); }
    private async void Save(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        var row = new CommandSnippet(_editing?.Id ?? CommandSnippetId.New(), Label.Text?.Trim() ?? "", Body.Text ?? "", Category.Text, ConfirmBeforeSend.IsChecked == true);
        var result = await _service.SaveAsync(row, _token);
        this.ShowResult(result.Error, T("Saved"), Feedback);
        if (result.Succeeded) { await Refresh(); Edit(row); }
    });
    private async void Delete(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (_editing is null) return;
        var result = await _service.DeleteAsync(_editing.Id, _token);
        this.ShowResult(result.Error, T("Deleted"), Feedback);
        if (result.Succeeded) { await Refresh(); Edit(null); }
    });
    private async void Fill(object? sender, RoutedEventArgs e) => await Prepare(false);
    private async void Execute(object? sender, RoutedEventArgs e) => await Prepare(true);
    private async Task Prepare(bool execute)
    {
        if (_targets.ElementAtOrDefault(Targets.SelectedIndex) is not { } target) { Feedback.Text = T("SelectTerminal"); return; }
        var text = Body.Text ?? "";
        _pending = (target, text, execute);
        if (!execute && ConfirmBeforeSend.IsChecked != true && !text.Contains('\n') && !text.Contains('\r')) { await Send(); return; }
        Destination.Text = target.Label + " · " + T(execute ? "Execute" : "FillIn");
        PreviewText.Text = text; PreviewPanel.IsVisible = true;
    }
    private void Cancel(object? sender, RoutedEventArgs e) { _pending = null; PreviewPanel.IsVisible = false; }
    private async void Confirm(object? sender, RoutedEventArgs e)
    {
        if (_pending is { } send) _pending = (send.Target, PreviewText.Text ?? "", send.Execute);
        await Send();
    }
    private Task Send() => Run(async () =>
    {
        if (_pending is not { } send) return;
        _pending = null; PreviewPanel.IsVisible = false;
        var result = await _service.SendTextAsync(send.Target.Channel, send.Text, send.Execute, _token);
        this.ShowResult(result.Error, T("Sent"), Feedback);
    });
    private async Task Run(Func<Task> action)
    {
        if (!IsEnabled || _token.IsCancellationRequested) return;
        IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        finally { IsEnabled = true; }
    }
}
