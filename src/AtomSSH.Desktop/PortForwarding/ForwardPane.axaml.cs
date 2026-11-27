using AtomSSH.Application.PortForwarding;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Desktop.Hosts;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Button = AtomUI.Desktop.Controls.Button;

namespace AtomSSH.Desktop.PortForwarding;

public partial class ForwardPane : UserControl
{
    private PortForwardAppService _service = null!;
    private HostLibraryViewModel _library = null!;
    private CancellationToken _token;
    private AtomSSH.Core.Terminal.SshSessionSnapshot[] _online = [];
    private SshSessionInstanceId[] _choices = [];
    private Guid? _connectConfirmation;
    private readonly Avalonia.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private Func<SshProfile, Task<SshSessionInstanceId?>> _connect = null!;
    private SshProfileId? _filter;
    private SshSessionInstanceId? _preferred;
    private IReadOnlyList<SshProfile> _hosts = [];
    private IReadOnlyList<PortForwardStatus> _statuses = [];
    private PortForwardProfile? _selected;
    private readonly Dictionary<Guid, string> _errors = [];
    private bool _busy;
    internal AtomSSH.Core.Ports.IHostKeyReview Identity { get; set; } = null!;
    internal AtomSSH.Application.Sessions.SessionAppService Sessions { get; set; } = null!;
    private IReadOnlyList<PortForwardProfile> _rules = [];
    private void SearchChanged(object? sender, TextChangedEventArgs e) { if (Rules is not null) Render(); }

    public ForwardPane()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Grid.SetColumn(RuleDrawer, e.NewSize.Width < 650 ? 0 : 1);
        _timer.Tick += async (_, _) =>
        {
            if (!IsEffectivelyVisible || _busy || _token.IsCancellationRequested) return;
            try { await RefreshRuntimeAsync(); }
            catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        };
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    private void FilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Rules is not null) Render();
    }
    private static string T(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    internal void Bind(PortForwardAppService service, HostLibraryViewModel library, CancellationToken token,
        Func<SshProfile, Task<SshSessionInstanceId?>> connect)
        => (_service, _library, _token, _connect) = (service, library, token, connect);

    internal async Task AutoStartAsync()
    {
        try
        {
            var rules = await _service.ListAsync(_token);
            if (!rules.Succeeded) { Feedback.Text = rules.Error!.Summary; return; }
            await Task.WhenAll(rules.Value!.Where(rule => rule.Lifetime == PortForwardLifetime.Persistent && rule.StartWithApplication)
                .Select(async rule =>
                {
                    using var background = new AtomSSH.Core.Credentials.BackgroundAuthentication();
                    var result = await _service.StartAsync(rule, _token);
                    if (!result.Succeeded) _errors[rule.Id] = result.Error!.Summary;
                }));
            if (IsVisible) await RefreshAsync();
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
    }

    internal async Task<bool> OpenAsync(SshProfileId? filter, SshSessionInstanceId? preferred)
    {
        if (_busy) return false;
        var rules = await _service.ListAsync(_token);
        if (!rules.Succeeded) { Feedback.Text = rules.Error!.Summary; return false; }
        _rules = rules.Value!;
        _filter = filter;
        _preferred = preferred;
        _hosts = _library.AllHosts.Where(host => filter is null || host.Id == filter).ToArray();
        Host.ItemsSource = _hosts.Select(host => host.Name).ToArray();
        Kind.ItemsSource = new[] { T("LocalForward"), T("RemoteForward"), T("DynamicForward") };
        KindFilter.ItemsSource = new[] { T("AllForwardKinds"), T("LocalForward"), T("RemoteForward"), T("DynamicForward") };
        KindFilter.SelectedIndex = 0;
        Lifetime.ItemsSource = new[] { T("PersistentRule"), T("SessionRule") };
        Editor.IsVisible = false;
        _selected = null;
        Feedback.Text = null;
        await RunAsync(RefreshRuntimeAsync);
        Render();
        return true;
    }

    private async Task RefreshAsync()
    {
        var rules = await _service.ListAsync(_token);
        if (!rules.Succeeded) { Feedback.Text = rules.Error!.Summary; return; }
        _rules = rules.Value!;
        await RefreshRuntimeAsync();
        Render();
    }
    private async Task RefreshRuntimeAsync()
    {
        var snapshots = await Sessions.ListSnapshotsAsync(_token);
        var states = await _service.ListRuntimeStatusAsync(_token);
        if (!snapshots.Succeeded || !states.Succeeded) return;
        var online = snapshots.Value!.Where(s => s.State == AtomSSH.Core.Terminal.SshSessionState.Connected)
            .OrderBy(s => s.StartedAt).ToArray();
        var changed = !_online.SequenceEqual(online) || !_statuses.OrderBy(s => s.InstanceId.Value).SequenceEqual(states.Value!.OrderBy(s => s.InstanceId.Value));
        _online = online;
        _statuses = states.Value!;
        if (changed) { UpdateSessions(); Render(); }
    }

    private void UpdateSessions()
    {
        var eligible = _online.Where(s => s.ProfileId == _selected?.ProfileId).ToArray();
        var previous = SessionChoice.SelectedIndex >= 0 && SessionChoice.SelectedIndex < _choices.Length
            ? _choices[SessionChoice.SelectedIndex] : _preferred;
        _choices = eligible.Select(s => s.Id).ToArray();
        SessionChoice.ItemsSource = eligible.Select(s => $"{s.StartedAt?.ToLocalTime():T} · {s.Id.Value.ToString()[..8]}").ToArray();
        SessionChoice.SelectedIndex = Array.FindIndex(_choices, id => id == previous);
        SessionChoice.IsVisible = _selected?.Lifetime == PortForwardLifetime.Session && _choices.Length > 1;
    }

    private void Render()
    {
        Rules.Children.Clear();
        var scope = _rules.Where(r => _filter is null || r.ProfileId == _filter).ToArray();
        RuleCount.Text = string.Format(T("RuleCount"), scope.Length, scope.Count(r => Running(r) is not null));
        foreach (var rule in _rules.Where(rule => (_filter is null || rule.ProfileId == _filter) &&
            (KindFilter.SelectedIndex < 1 || KindFilter.SelectedIndex == (int)rule.Kind + 1) &&
            rule.Name.Contains(SearchRules.Text ?? "", StringComparison.OrdinalIgnoreCase)))
        {
            var state = _errors.GetValueOrDefault(rule.Id) ?? T(Running(rule) is null ? "RuleStopped" : "RuleRunning");
            var effective = Running(rule)?.ActiveProfile ?? rule;
            var listener = effective.Kind == PortForwardKind.Remote ? effective.Remote! : effective.Local;
            var target = effective.Kind == PortForwardKind.Remote ? effective.Local : effective.Remote;
            var endpoints = $"{listener.Host}:{listener.Port}" + (target is null ? "" : $" → {target.Host}:{target.Port}");
            var kind = T(effective.Kind switch { PortForwardKind.Local => "LocalForward", PortForwardKind.Remote => "RemoteForward", _ => "DynamicForward" });
            var row = new StackPanel { Spacing = 3 };
            row.Children.Add(new TextBlock { Text = $"{rule.Name}   ·   {state}", FontWeight = Avalonia.Media.FontWeight.SemiBold });
            var description = new TextBlock { Text = $"{_library.FindHost(rule.ProfileId)?.Name} · {kind} · {endpoints}", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            description.Classes.Add("secondary");
            row.Children.Add(description);
            var button = new Button { Content = row, MinHeight = 52, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            button.Click += (_, _) => Edit(rule);
            Rules.Children.Add(button);
        }
        if (Rules.Children.Count == 0) Rules.Children.Add(new TextBlock { Text = T("NoRule") });
        if (_selected is not null)
            Toggle.Content = T(Running(_selected) is not null ? "StopRule" : _connectConfirmation == _selected.Id ? "ConnectFirst" : "StartRule");
    }

    private PortForwardStatus? Running(PortForwardProfile rule) =>
        _statuses.FirstOrDefault(status => status.PortForwardProfileId == rule.Id && status.State == PortForwardState.Running);

    private void Edit(PortForwardProfile? rule)
    {
        _selected = rule;
        RuleTitle.Text = rule?.Name ?? T("NewRule");
        _connectConfirmation = null;
        UpdateSessions();
        RuleName.Text = rule?.Name;
        Host.SelectedIndex = rule is null ? (_hosts.Count == 0 ? -1 : 0) : _hosts.ToList().FindIndex(host => host.Id == rule.ProfileId);
        Kind.SelectedIndex = (int)(rule?.Kind ?? PortForwardKind.Local);
        Lifetime.SelectedIndex = (int)(rule?.Lifetime ?? (_filter is null ? PortForwardLifetime.Persistent : PortForwardLifetime.Session));
        AutoStart.IsChecked = rule?.StartWithApplication == true;
        LocalAddress.Text = rule?.Local.Host ?? "127.0.0.1";
        LocalPort.Text = rule?.Local.Port.ToString();
        RemoteAddress.Text = rule?.Remote?.Host ?? "127.0.0.1";
        RemotePort.Text = rule?.Remote?.Port.ToString();
        Toggle.IsEnabled = rule is not null;
        Toggle.Content = T(rule is null || Running(rule) is null ? "StartRule" : "StopRule");
        Editor.IsVisible = true;
    }

    private void KindChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (RemoteFields is null || Lifetime is null || AutoStart is null) return;
        RemoteFields.IsVisible = Kind.SelectedIndex != (int)PortForwardKind.DynamicSocks;
        AutoStart.IsEnabled = Lifetime.SelectedIndex == (int)PortForwardLifetime.Persistent;
        if (!AutoStart.IsEnabled) AutoStart.IsChecked = false;
    }

    private void NewRule(object? sender, RoutedEventArgs e) => Edit(null);
    private async void SaveRule(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (Host.SelectedIndex < 0) { Feedback.Text = T("SelectHost"); return; }
        var kind = (PortForwardKind)Kind.SelectedIndex;
        int remote = 0;
        if (!int.TryParse(LocalPort.Text, out var local) || kind != PortForwardKind.DynamicSocks && !int.TryParse(RemotePort.Text, out remote))
        { Feedback.Text = T("InvalidPort"); return; }
        var rule = new PortForwardProfile(_selected?.Id ?? Guid.NewGuid(), RuleName.Text?.Trim() ?? "", _hosts[Host.SelectedIndex].Id,
            kind, new(LocalAddress.Text?.Trim() ?? "", local), kind == PortForwardKind.DynamicSocks ? null : new(RemoteAddress.Text?.Trim() ?? "", remote),
            (PortForwardLifetime)Lifetime.SelectedIndex, AutoStart.IsChecked == true);
        var result = await _service.SaveAsync(rule, _token);
        this.ShowResult(result.Error, T(Running(rule) is null ? "Saved" : "ForwardChangesNextStart"), Feedback);
        if (result.Succeeded)
        {
            Edit(rule);
            await RefreshAsync();
            if (sender == SaveStartButton && Running(rule) is null) await ToggleSelectedAsync();
        }
    });

    private async void DeleteRule(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_selected is not { } rule) return;
        var result = await _service.DeleteAsync(rule.Id, _token);
        this.ShowResult(result.Error, T("Deleted"), Feedback);
        if (!result.Succeeded) return;
        _selected = null;
        Editor.IsVisible = false;
        await RefreshAsync();
    });

    private async void ToggleRule(object? sender, RoutedEventArgs e) => await RunAsync(ToggleSelectedAsync);
    private async Task ToggleSelectedAsync()
    {
        if (_selected is not { } rule) return;
        _errors.Remove(rule.Id);
        if (Running(rule) is { } active)
        {
            var stop = await _service.StopAsync(active.InstanceId, _token);
            this.ShowResult(stop.Error, T("RuleStopped"), Feedback);
        }
        else
        {
            SshSessionInstanceId? session = null;
            if (rule.Lifetime == PortForwardLifetime.Session && _choices.Length > 0)
            {
                if (_choices.Length == 1) session = _choices[0];
                else if (SessionChoice.SelectedIndex >= 0) session = _choices[SessionChoice.SelectedIndex];
                else { Feedback.Text = T("ChooseForwardSession"); return; }
            }
            if (rule.Lifetime == PortForwardLifetime.Session && session is null)
            {
                if (_connectConfirmation != rule.Id) { _connectConfirmation = rule.Id; Toggle.Content = T("ConnectFirst"); return; }
                var host = _library.FindHost(rule.ProfileId);
                if (host is null || (session = await _connect(host)) is null) return;
            }
            var result = await StartConfirmedAsync(rule, session);
            if (!result.Succeeded) _errors[rule.Id] = result.Error!.Summary;
            this.ShowResult(result.Error, T("RuleRunning"), Feedback);
        }
        await RefreshAsync();
    }

    private async Task<AtomSSH.Core.Results.OperationResult<PortForwardInstanceId>> StartConfirmedAsync(PortForwardProfile rule, SshSessionInstanceId? session)
    {
        var result = await _service.StartAsync(rule, _token, session);
        while (result.Error?.HostKey is { } key)
        {
            var accepted = await Identity.ReviewAsync(key, _token);
            if (!accepted.Succeeded) return AtomSSH.Core.Results.OperationResult<PortForwardInstanceId>.Failure(accepted.Error!);
            result = await _service.StartAsync(rule, _token, session);
        }
        return result;
    }

    private void Dismiss(object? sender, RoutedEventArgs e) { _selected = null; Editor.IsVisible = false; }

    private async void BatchRules(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        await RefreshAsync();
        var start = sender == StartAllButton;
        foreach (var rule in _rules.Where(r => _filter == null || r.ProfileId == _filter))
        {
            var running = Running(rule);
            if (start == (running != null)) continue;
            _errors.Remove(rule.Id);
            if (!start)
            {
                var stopped = await _service.StopAsync(running!.InstanceId, _token);
                if (!stopped.Succeeded) _errors[rule.Id] = stopped.Error!.Summary;
                continue;
            }
            SshSessionInstanceId? session = null;
            if (rule.Lifetime == PortForwardLifetime.Session)
            {
                var eligible = _online.Where(s => s.ProfileId == rule.ProfileId).Select(s => s.Id).ToArray();
                if (_preferred is {} preferred && eligible.Contains(preferred)) session = preferred;
                else if (eligible.Length == 1) session = eligible[0];
                else { _errors[rule.Id] = T(eligible.Length == 0 ? "ConnectFirst" : "ChooseForwardSession"); continue; }
            }
            var launched = await StartConfirmedAsync(rule, session);
            if (!launched.Succeeded) _errors[rule.Id] = launched.Error!.Summary;
        }
        await RefreshAsync();
    });

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy || _token.IsCancellationRequested) return;
        _busy = true;
        IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        finally { IsEnabled = true; _busy = false; }
    }
}
