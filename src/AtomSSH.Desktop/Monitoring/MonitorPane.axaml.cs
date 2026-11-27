using AtomSSH.Application.Monitoring;
using AtomSSH.Core.Monitoring;
using AtomSSH.Desktop.Hosts;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AtomSSH.Desktop.Monitoring;

public partial class MonitorPane : UserControl
{
    private MonitorAppService _service = null!;
    private HostLibraryViewModel _library = null!;
    internal AtomSSH.Core.Ports.IHostKeyReview Identity { get; set; } = null!;
    private CancellationToken _token;
    private MonitorPanel[] _panels = [];
    private MonitorPanel? _draft;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    public MonitorPane()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => { if (IsVisible && _service is not null) Render(); };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }
    internal void Bind(MonitorAppService service, HostLibraryViewModel library, CancellationToken token) =>
        (_service, _library, _token) = (service, library, token);
    private static string T(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    internal void Open()
    {
        Host.ItemsSource = _library.AllHosts.Select(h => h.Name).ToArray();
        Host.SelectedIndex = _library.AllHosts.Any() ? 0 : -1;
        GroupChoice.ItemsSource = new[] { T("AllGroups") }.Concat(_library.AllHosts.Select(h => h.Group?.Name ?? T("Unassigned")).Distinct().Order()).ToArray();
        GroupChoice.SelectedIndex = 0;
        Range.ItemsSource = new[] { T("AllEvents"), T("Today"), T("Last24") };
        Range.SelectedIndex = 0;
        PanelEditor.IsVisible = false;
        Reload(_draft?.Id);
        Sort.ItemsSource = new[] { T("Name"), "CPU %", "RAM %", "Disk %" }; Sort.SelectedIndex = 0; CommandText.Text = _service.CollectionCommand;
        _timer.Start();
    }
    private void Reload(Guid? id)
    {
        _panels = _service.Snapshot().Panels;
        Panels.ItemsSource = _panels.Select(p => p.Name).ToArray();
        Panels.SelectedIndex = Array.FindIndex(_panels, p => p.Id == id);
        if (Panels.SelectedIndex < 0 && _panels.Length > 0) Panels.SelectedIndex = 0;
        Edit(_panels.ElementAtOrDefault(Panels.SelectedIndex));
    }
    private void Edit(MonitorPanel? panel)
    {
        _draft = panel ?? new(Guid.NewGuid(), "", false, 80, []);
        Label.Text = _draft.Name;
        Paused.IsChecked = _draft.Paused;
        Seconds.Text = _draft.IntervalSeconds.ToString();
        DefaultThreshold.Text = _draft.DefaultThreshold.ToString();
        ShowHostThreshold();
        Render();
    }
    private void Pick(object? sender, SelectionChangedEventArgs e)
    {
        if (Panels.SelectedIndex >= 0 && Panels.SelectedIndex < _panels.Length) Edit(_panels[Panels.SelectedIndex]);
    }
    private void PickHost(object? sender, SelectionChangedEventArgs e) => ShowHostThreshold();
    private void ShowHostThreshold()
    {
        if (_library is null || Override is null || Host.SelectedIndex < 0) return;
        Override.Text = _draft?.Hosts.GetValueOrDefault(_library.AllHosts[Host.SelectedIndex].Id.Value)?.ToString();
    }
    private void New(object? sender, RoutedEventArgs e) { Panels.SelectedIndex = -1; Edit(null); PanelEditor.IsVisible = true; Label.Focus(); }
    private void Settings(object? sender, RoutedEventArgs e) => PanelEditor.IsVisible = true;
    private void CloseEditor(object? sender, RoutedEventArgs e) { PanelEditor.IsVisible = false; Reload(_draft?.Id); }
    private async void ToggleSampling(object? sender, RoutedEventArgs e)
    {
        if (_panels.ElementAtOrDefault(Panels.SelectedIndex) is not { } saved) return;
        IsEnabled = false;
        try
        {
            var result = await _service.SaveAsync(saved with { Paused = !saved.Paused }, false, _token);
            this.ShowResult(result.Error, T("Saved"), Feedback);
            if (result.Succeeded) Reload(saved.Id);
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        finally { IsEnabled = true; }
    }
    private async void Save(object? sender, RoutedEventArgs e) => await CommitAsync(null, false);
    private async void Delete(object? sender, RoutedEventArgs e) => await CommitAsync(null, true);
    private async void AddHost(object? sender, RoutedEventArgs e) => await CommitAsync(true, false);
    private async void RemoveHost(object? sender, RoutedEventArgs e) => await CommitAsync(false, false);
    private async Task CommitAsync(bool? include, bool delete)
    {
        if (_draft is null || !IsEnabled) return;
        if (!double.TryParse(DefaultThreshold.Text, out var threshold)) { Feedback.Text = T("Threshold"); return; }
        var members = new Dictionary<Guid, double?>(_draft.Hosts);
        if (include.HasValue)
        {
            if (_library.AllHosts.ElementAtOrDefault(Host.SelectedIndex) is not { } host) return;
            if (include.Value)
            {
                double? value = null;
                if (!string.IsNullOrWhiteSpace(Override.Text))
                {
                    if (!double.TryParse(Override.Text, out var limit)) { Feedback.Text = T("OverrideThreshold"); return; }
                    value = limit;
                }
                members[host.Id.Value] = value;
            }
            else members.Remove(host.Id.Value);
        }
        if (!int.TryParse(Seconds.Text, out var interval) || interval < 1) { Feedback.Text = T("PositiveNumber"); return; }
        var panel = _draft with { IntervalSeconds = interval, Name = Label.Text?.Trim() ?? "", Hosts = members, Paused = Paused.IsChecked == true, DefaultThreshold = threshold };
        IsEnabled = false;
        try
        {
            var result = await _service.SaveAsync(panel, delete, _token);
            this.ShowResult(result.Error, T(delete ? "Deleted" : "Saved"), Feedback);
            if (result.Succeeded) { Reload(panel.Id); if (include is null) PanelEditor.IsVisible = false; }
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        finally { IsEnabled = true; }
    }

    private void SortChanged(object? sender, SelectionChangedEventArgs e) => Render();
    private void Render()
    {
        if (_service is null || _draft is null) return;
        var state = _service.Snapshot();
        string HostName(Guid id) => _library.AllHosts.FirstOrDefault(h => h.Id.Value == id)?.Name ?? id.ToString();
        Metrics.Children.Clear();
        var monitored = _draft.Hosts.Keys.Where(id => GroupChoice.SelectedIndex <= 0 ||
            (_library.AllHosts.FirstOrDefault(h => h.Id.Value == id)?.Group?.Name ?? T("Unassigned")) == GroupChoice.SelectedItem as string);
        var samples = monitored.ToDictionary(host => host, host => _service.ForPanel(_draft.Id, host).Sample);
        var observations = samples.Values.Select(s => s?.Reachability).OfType<AtomSSH.Core.Network.EndpointObservation>().ToArray();
        var reachable = observations.Where(o => o.Error is null).ToArray();
        TotalHosts.Text = samples.Count.ToString();
        OnlineHosts.Text = reachable.Length.ToString();
        OfflineHosts.Text = (observations.Length - reachable.Length).ToString();
        Latency.Text = reachable.Length > 0 ? $"{reachable.Average(o => o.Elapsed.TotalMilliseconds):N0} ms" : "—";
        EmptyPanel.IsVisible = samples.Count == 0;
        EmptyPanel.Text = T(_panels.Length == 0 ? "NoPanels" : "MonitorEmpty");
        PauseButton.Content = T(_draft.Paused ? "ResumeSampling" : "PauseSampling");
        PauseButton.IsEnabled = PanelSettingsButton.IsEnabled = Panels.SelectedIndex >= 0;
        var sort = Sort.SelectedItem as string ?? "";
        var ordered = Sort.SelectedIndex > 0 ? samples.Keys.OrderByDescending(id => samples[id]?.Metrics.Where(m => m.Key.StartsWith(sort, StringComparison.Ordinal))
            .Select(m => m.Value).DefaultIfEmpty(-1).Max() ?? -1) : samples.Keys.OrderBy(HostName);
        foreach (var host in ordered)
        {
            var card = new StackPanel { Spacing = 5 };
            var border = new Border { Width = 228, Margin = new Avalonia.Thickness(0, 0, 8, 8), Child = card };
            border.Classes.Add("card");
            Metrics.Children.Add(border);
            card.Children.Add(new TextBlock { Text = HostName(host), FontWeight = Avalonia.Media.FontWeight.Bold });
            var (sample, lastSuccess) = _service.ForPanel(_draft.Id, host);
            if (sample is null)
            { card.Children.Add(new TextBlock { Text = T("AwaitingSample") }); continue; }
            card.Children.Add(new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = $"{sample.Time.LocalDateTime:T}  {sample.Error?.Summary}" });
            if (sample.Error is not null && lastSuccess.HasValue) card.Children.Add(new TextBlock { Text = T("LastSuccessfulSample") + " · " + lastSuccess.Value.LocalDateTime.ToString("T") });
            if (sample.Error is not null)
            {
                var retry = new AtomUI.Desktop.Controls.Button { Content = T("Retry") };
                retry.Click += (_, _) => _service.RetryNow(host);
                card.Children.Add(retry);
            }
            if (sample.Error?.HostKey is { } key)
            {
                var review = new AtomUI.Desktop.Controls.Button { Content = T("ResolveIdentity") };
                review.Click += async (_, _) =>
                {
                    try
                    {
                        var accepted = await Identity.ReviewAsync(key, _token);
                        if (accepted.Error?.Kind == AtomSSH.Core.Results.SshErrorKind.Cancelled) return;
                        this.ShowResult(accepted.Error, T("Saved"), Feedback);
                        if (accepted.Succeeded) _service.RetryNow(host);
                    }
                    catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
                };
                card.Children.Add(review);
            }
            var cpu = _service.CpuTrend(_draft.Id, host);
            if (cpu.Length >= 2)
            {
                var points = new Avalonia.Points();
                for (var index = 0; index < cpu.Length; index++)
                    points.Add(new Avalonia.Point(index * 180d / (cpu.Length - 1), 27 - Math.Clamp(cpu[index], 0, 100) * .25));
                var trend = new Avalonia.Controls.Shapes.Polyline
                {
                    Points = points, Width = 180, Height = 30, StrokeThickness = 1.5,
                    Stroke = (Avalonia.Media.IBrush)Avalonia.Application.Current!.Resources["SelectedInk"]!
                };
                ToolTip.SetTip(trend, T("CpuTrend"));
                card.Children.Add(trend);
            }
            foreach (var (metric, value) in sample.Metrics)
            {
                card.Children.Add(new TextBlock { Text = $"{metric}   {value:N1}" });
                if (metric.Contains('%')) card.Children.Add(new AtomUI.Desktop.Controls.ProgressBar { Value = Math.Clamp(value, 0, 100), Height = 4 });
            }
        }
        Events.Text = string.Join(Environment.NewLine, state.Events.Where(e => (e.Panel is null || e.Panel == _draft.Id) && (Range.SelectedIndex switch { 1 => e.Time.LocalDateTime.Date == DateTime.Today, 2 => e.Time >= DateTimeOffset.Now.AddDays(-1), _ => true }))
            .Select(e => $"{e.Time.LocalDateTime:T} · {HostName(e.Host)} · {e.Source} · {e.Message}"));
        if (Events.Text.Length == 0) Events.Text = T("NoEvents");
    }
}
