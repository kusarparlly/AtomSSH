using AtomSSH.Application.Network;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Desktop.Hosts;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AtomSSH.Desktop.Network;

public partial class ProxyPane : UserControl
{
    private HostLibraryViewModel _library = null!;
    private ProxyAppService _service = null!;
    private CancellationToken _token;
    private ProxyCatalog _catalog = new();
    private ProxyProfile[] _filtered = [], _replacements = [];
    private CredentialMetadata[] _passwords = [];
    private Guid[] _reviewed = [];
    private ProxyProfile? _editing;
    private bool _loading;
    private IHostKeyReview _identity = null!;
    internal NetworkInventoryAppService InventoryService { get; set; } = null!;
    internal event Action<AtomSSH.Core.Profiles.SshProfile, ConnectionRoute>? TerminalRequested;
    private NetworkSpace[] _spaces = [];
    private NetworkNode[] _nodes = [];
    public ProxyPane()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Grid.SetColumn(ProxyDrawer, e.NewSize.Width < 680 ? 0 : 1);
    }
    private static string T(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    internal void Bind(ProxyAppService service, HostLibraryViewModel library, IHostKeyReview identity, CancellationToken token) =>
        (_service, _library, _identity, _token) = (service, library, identity, token);

    internal async Task<bool> OpenAsync()
    {
        if (_loading) return false;
        var loaded = false;
        await RunAsync(async () =>
        {
            loaded = await LoadSpacesAsync(null) && await RefreshAsync();
            if (loaded) ShowCatalog();
        });
        return loaded;
    }

    private void ShowCatalog()
    {
        Protocol.ItemsSource = new[] { "SOCKS5", "HTTP CONNECT" };
        _passwords = _library.Credentials.Where(c => c.Kind == CredentialKind.Password).ToArray();
        Secret.ItemsSource = new[] { "—" }.Concat(_passwords.Select(c => c.Name)).ToArray();
        Target.ItemsSource = _library.AllHosts.Select(h => h.Name).ToArray();
        Jump.ItemsSource = new[] { T("Direct") }.Concat(_library.AllHosts.Select(h => h.Name)).ToArray();
        Target.SelectedIndex = _library.AllHosts.Count == 0 ? -1 : 0;
        Roles.ItemsSource = new[] { "Target", "Jump host", "Gateway" }; Roles.SelectedIndex = 0;
        ProxyDrawer.IsVisible = false;
        SetTarget();
    }

    private async Task<bool> RefreshAsync()
    {
        var result = await _service.ReadAsync(_token);
        if (!result.Succeeded) { Feedback.Text = result.Error!.Summary; return false; }
        _catalog = result.Value!;
        Binding.ItemsSource = new[] { T("NoProxy") }.Concat(_catalog.Proxies.Select(p => p.Name)).ToArray();
        Filter();
        SetTarget();
        return true;
    }
    private async Task<bool> LoadSpacesAsync(Guid? selected)
    {
        var result = await InventoryService.ListSpacesAsync(_token);
        if (!result.Succeeded) { Feedback.Text = result.Error!.Summary; return false; }
        _spaces = result.Value!.ToArray(); Spaces.ItemsSource = _spaces.Select(s => s.Name).ToArray();
        Spaces.SelectedIndex = selected is { } id ? Array.FindIndex(_spaces, s => s.Id == id) : (_spaces.Length > 0 ? 0 : -1);
        return await LoadNodesAsync();
    }
    private async Task<bool> LoadNodesAsync()
    {
        var space = _spaces.ElementAtOrDefault(Spaces.SelectedIndex);
        if (space is null) { _nodes = []; Nodes.ItemsSource = null; return true; }
        var result = await InventoryService.ListNodesAsync(space.Id, _token);
        if (!result.Succeeded) { Feedback.Text = result.Error!.Summary; return false; }
        _nodes = result.Value!.ToArray(); Nodes.ItemsSource = _nodes.Select(n => n.Name + " · " + n.Role).ToArray();
        return true;
    }
    private async void PickSpace(object? sender, SelectionChangedEventArgs e)
    {
        if (!_loading) await RunAsync(LoadNodesAsync);
    }
    private async void AddSpace(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var space = new NetworkSpace(Guid.NewGuid(), SpaceName.Text?.Trim() ?? "");
        var result = await InventoryService.SaveSpaceAsync(space, _token); Report(result);
        if (result.Succeeded) { SpaceName.Text = null; await LoadSpacesAsync(space.Id); }
    });
    private async void RemoveSpace(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_spaces.ElementAtOrDefault(Spaces.SelectedIndex) is not { } space) return;
        var result = await InventoryService.DeleteSpaceAsync(space.Id, _token); Report(result); if (result.Succeeded) await LoadSpacesAsync(null);
    });
    private async void AddNode(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_spaces.ElementAtOrDefault(Spaces.SelectedIndex) is not { } space || _library.AllHosts.ElementAtOrDefault(Target.SelectedIndex) is not { } host) return;
        var existing = _nodes.FirstOrDefault(n => n.ProfileId == host.Id);
        var result = await InventoryService.SaveNodeAsync(new(existing?.Id ?? AtomSSH.Core.ValueObjects.NetworkNodeId.New(), space.Id, host.Name, new(host.Endpoint.Host.Value, host.Endpoint.Port), host.Id, (NetworkNodeRole)Roles.SelectedIndex), _token);
        Report(result); if (result.Succeeded) await LoadNodesAsync();
    });
    private async void RemoveNode(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_nodes.ElementAtOrDefault(Nodes.SelectedIndex) is not { } node) return;
        var result = await InventoryService.DeleteNodeAsync(node.Id, _token); Report(result); if (result.Succeeded) await LoadNodesAsync();
    });
    private async void OpenNode(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_nodes.ElementAtOrDefault(Nodes.SelectedIndex) is not { } node || _library.FindHost(node.ProfileId) is not { } host) return;
        var result = await InventoryService.PlanRouteAsync(new ConnectionRoutePlanningRequest(host, node.NetworkSpaceId), _token);
        if (result.Value is { } route) TerminalRequested?.Invoke(host, route); else Report(OperationResult.Failure(result.Error!));
    });
    private async void PreviewOnce(object? sender, RoutedEventArgs e) => await PlanOnce(false);
    private async void OpenOnce(object? sender, RoutedEventArgs e) => await PlanOnce(true);
    private Task PlanOnce(bool open) => RunAsync(async () =>
    {
        if (_library.AllHosts.ElementAtOrDefault(Target.SelectedIndex) is not { } host) return;
        var jump = _library.AllHosts.ElementAtOrDefault(Jump.SelectedIndex - 1);
        var result = await InventoryService.PlanRouteAsync(new ConnectionRoutePlanningRequest(host with { JumpHostProfileId = null }, PreferredJumpHostProfileId: jump?.Id, AllowInventoryFallback: false), _token);
        if (result.Value is not { } route) { Feedback.Text = result.Error!.Summary; return; }
        var proxy = _catalog.Proxies.ElementAtOrDefault(Binding.SelectedIndex - 1);
        route = route with { Proxy = proxy };
        Feedback.Text = string.Join(" → ", (proxy is null ? Array.Empty<string>() : new[] { proxy.Name }).Concat(route.JumpHosts.Select(h => h.Endpoint.Host.Value)).Append(route.Target.Host.Value));
        if (open) TerminalRequested?.Invoke(host, route);
    });
    private void SearchChanged(object? sender, TextChangedEventArgs e) => Filter();
    private void Filter()
    {
        _filtered = _catalog.Proxies.Where(p => p.Name.Contains(SearchBox.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assets.ItemsSource = _filtered.Select(p => $"{p.Name}   ·   {p.Protocol}\n{p.Host}:{p.Port}   ·   {T("ProxyUsage")} {_catalog.HostBindings.Values.Count(id => id == p.Id)}").ToArray();
    }
    private void TargetChanged(object? sender, SelectionChangedEventArgs e) => SetTarget();
    private void SetTarget()
    {
        if (_library is null || Target.SelectedIndex < 0 || Jump is null) return;
        var host = _library.AllHosts[Target.SelectedIndex];
        Binding.SelectedIndex = _catalog.Proxies.FindIndex(p => p.Id == _catalog.HostBindings.GetValueOrDefault(host.Id.Value)) + 1;
        Jump.SelectedIndex = _library.AllHosts.ToList().FindIndex(h => h.Id == host.JumpHostProfileId) + 1;
    }
    private void Selected(object? sender, SelectionChangedEventArgs e)
    {
        if (Assets.SelectedIndex >= 0 && Assets.SelectedIndex < _filtered.Length) Edit(_filtered[Assets.SelectedIndex]);
    }
    private void New(object? sender, RoutedEventArgs e) { Assets.SelectedIndex = -1; Edit(null); }
    private void Copy(object? sender, RoutedEventArgs e)
    {
        if (_editing is { } saved) Edit(saved with { Id = Guid.NewGuid(), Name = saved.Name + " (2)" });
    }
    private void CloseDrawer(object? sender, RoutedEventArgs e) { Assets.SelectedIndex = -1; ProxyDrawer.IsVisible = false; Feedback.Text = null; }
    private void Edit(ProxyProfile? p)
    {
        Review.IsVisible = false;
        _editing = p;
        EditorTitle.Text = p?.Name ?? T("NewProxy");
        ProxyDrawer.IsVisible = true;
        Feedback.Text = null;
        Label.Text = p?.Name;
        Address.Text = p?.Host;
        Port.Text = (p?.Port ?? 1080).ToString();
        Protocol.SelectedIndex = (int)(p?.Protocol ?? ProxyProtocol.Socks5);
        Login.Text = p?.UserName;
        Secret.SelectedIndex = Array.FindIndex(_passwords, c => c.Ref == p?.Password) + 1;
    }
    private ProxyProfile? Draft()
    {
        if (!int.TryParse(Port.Text, out var port) || port is < 1 or > 65535 || string.IsNullOrWhiteSpace(Address.Text))
        { Feedback.Text = T("InvalidPort"); return null; }
        return new(_editing?.Id ?? Guid.NewGuid(), Label.Text?.Trim() ?? "", (ProxyProtocol)Protocol.SelectedIndex,
            Address.Text.Trim(), port, Login.Text?.Trim(), Secret.SelectedIndex > 0 ? _passwords[Secret.SelectedIndex - 1].Ref : null);
    }

    private async void BindHost(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var host = _library.AllHosts.ElementAtOrDefault(Target.SelectedIndex);
        if (host is null || Binding.SelectedIndex < 0) return;
        Report(await _service.BindAsync(host.Id, Binding.SelectedIndex == 0 ? null : _catalog.Proxies[Binding.SelectedIndex - 1].Id, _token));
        await RefreshAsync();
    });
    private async void SaveJump(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var host = _library.AllHosts.ElementAtOrDefault(Target.SelectedIndex);
        if (host is null || Jump.SelectedIndex < 0) return;
        var jump = _library.AllHosts.ElementAtOrDefault(Jump.SelectedIndex - 1);
        var draft = host with { JumpHostProfileId = jump?.Id };
        var result = await _library.SaveAsync(draft, _token);
        Report(result);
        if (result.Succeeded) await OpenHostListAsync(host.Id);
    });
    private Task OpenHostListAsync(AtomSSH.Core.ValueObjects.SshProfileId selected)
    {
        Target.ItemsSource = _library.AllHosts.Select(h => h.Name).ToArray();
        Jump.ItemsSource = new[] { T("Direct") }.Concat(_library.AllHosts.Select(h => h.Name)).ToArray();
        Target.SelectedIndex = _library.AllHosts.ToList().FindIndex(h => h.Id == selected);
        SetTarget();
        return Task.CompletedTask;
    }
    private async void Save(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (Draft() is not { } draft) return;
        var result = await _service.SaveAsync(draft, _token);
        Report(result);
        if (result.Succeeded) { await RefreshAsync(); Edit(draft); }
    });
    private async void Test(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var host = _library.AllHosts.ElementAtOrDefault(Target.SelectedIndex);
        if (host is null) { Feedback.Text = T("SelectHost"); return; }
        if (Draft() is not { } draft) return;
        var jump = _library.AllHosts.ElementAtOrDefault(Jump.SelectedIndex - 1);
        var request = new ConnectionRoutePlanningRequest(host with { JumpHostProfileId = null }, PreferredJumpHostProfileId: jump?.Id, AllowInventoryFallback: false);
        var result = await _service.TestAsync(host, draft, _token, request);
        while (result.Error?.HostKey is { } observation)
        {
            var accepted = await _identity.ReviewAsync(observation, _token);
            if (!accepted.Succeeded) { result = OperationResult.Failure(accepted.Error!); break; }
            result = await _service.TestAsync(host, draft, _token, request);
        }
        this.ShowResult(result.Error, T("Connected"), Feedback);
    });
    private void ReviewDelete(object? sender, RoutedEventArgs e)
    {
        if (_editing is not { } proxy) return;
        _reviewed = _catalog.HostBindings.Where(pair => pair.Value == proxy.Id).Select(pair => pair.Key).ToArray();
        Impact.Text = T("AffectedHosts") + " · " + string.Join(", ", _reviewed.Select(id =>
            _library.AllHosts.FirstOrDefault(h => h.Id.Value == id)?.Name ?? id.ToString()));
        _replacements = _catalog.Proxies.Where(p => p.Id != proxy.Id).ToArray();
        Replacement.ItemsSource = new[] { T("NoProxy") }.Concat(_replacements.Select(p => p.Name)).ToArray();
        Replacement.SelectedIndex = 0;
        Review.IsVisible = true;
    }
    private void CancelDelete(object? sender, RoutedEventArgs e) => Review.IsVisible = false;
    private async void Delete(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_editing is null || Replacement.SelectedIndex < 0) return;
        var result = await _service.DeleteAsync(_editing.Id, Replacement.SelectedIndex == 0 ? null :
            _replacements[Replacement.SelectedIndex - 1].Id, _reviewed, _token);
        this.ShowResult(result.Error, T("Deleted"), Feedback);
        await RefreshAsync();
        if (result.Succeeded) Edit(null);
        else Review.IsVisible = false;
    });
    private void Report(OperationResult result) => this.ShowResult(result.Error, T("Saved"), Feedback);
    private async Task RunAsync(Func<Task> action)
    {
        if (_loading || _token.IsCancellationRequested) return;
        _loading = true;
        IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        finally { _loading = false; IsEnabled = true; }
    }
}
