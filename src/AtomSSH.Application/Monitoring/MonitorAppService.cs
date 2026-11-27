using AtomSSH.Application.Profiles;
using AtomSSH.Core.Monitoring;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Monitoring;

public sealed class MonitorAppService(IMonitorPanelStore store, ISshProfileRepository hosts, IConnectionRoutePlanner planner,
    ILinuxMonitorSource source, INetworkDiagnosticsService diagnostics, ProfileReferenceCoordinator references) : IAsyncDisposable
{
    private readonly SemaphoreSlim _writes = new(1);
    private readonly object _gate = new();
    private List<MonitorPanel> _panels = [];
    private readonly Dictionary<Guid, (CancellationTokenSource Stop, Task Task)> _workers = [];
    private readonly Dictionary<Guid, SemaphoreSlim> _wake = [];
    private readonly HashSet<Guid> _interactive = [];
    public void RetryNow(Guid id)
    {
        lock (_gate)
        {
            if (!_wake.TryGetValue(id, out var wake)) return;
            _interactive.Add(id);
            if (wake.CurrentCount == 0) wake.Release();
        }
    }
    private readonly Dictionary<Guid, HostSample> _samples = [];
    private readonly Dictionary<(Guid Panel, Guid Host), HostSample> _panelSamples = [];
    private readonly Dictionary<(Guid Panel, Guid Host), Queue<double>> _trends = [];
    private readonly Dictionary<(Guid Panel, Guid Host), DateTimeOffset> _successful = [];
    public string CollectionCommand => source.CollectionCommand;
    public double[] CpuTrend(Guid panel, Guid host)
    {
        lock (_gate) return _trends.TryGetValue((panel, host), out var trend) ? trend.ToArray() : [];
    }
    public (HostSample? Sample, DateTimeOffset? LastSuccess) ForPanel(Guid panel, Guid host)
    {
        lock (_gate) return (_panelSamples.GetValueOrDefault((panel, host)), _successful.TryGetValue((panel, host), out var last) ? last : null);
    }
    private readonly Queue<MonitorEvent> _events = new();
    private readonly Dictionary<(Guid Panel, Guid Host, string Metric), Alarm> _alarms = [];
    private bool _stopping;
    private sealed class Alarm { public int High, Normal; public bool Active; }

    public (MonitorPanel[] Panels, Dictionary<Guid, HostSample> Samples, MonitorEvent[] Events) Snapshot()
    {
        lock (_gate) return (_panels.Select(Clone).ToArray(), new(_samples), _events.Reverse().ToArray());
    }
    private static MonitorPanel Clone(MonitorPanel panel) => panel with { Hosts = new(panel.Hosts) };

    public async Task<OperationResult> LoadAsync(CancellationToken token)
    {
        await _writes.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var result = await store.ReadAsync(token).ConfigureAwait(false);
            if (!result.Succeeded) return OperationResult.Failure(result.Error!);
            await ReconcileAsync(result.Value!).ConfigureAwait(false);
            return OperationResult.Success();
        }
        finally { _writes.Release(); }
    }

    public async Task<OperationResult> SaveAsync(MonitorPanel panel, bool delete, CancellationToken token)
    {
        panel = Clone(panel);
        if (!delete && (string.IsNullOrWhiteSpace(panel.Name) || panel.IntervalSeconds is < 1 or > 86400 || !Valid(panel.DefaultThreshold) || panel.Hosts.Values.Any(x => x.HasValue && !Valid(x.Value))))
            return OperationResult.Failure(new(SshErrorKind.Validation, "Enter a panel name and a percentage between 0 and 100."));
        if (!delete && panel.Hosts.ContainsKey(Guid.Empty))
            return OperationResult.Failure(new(SshErrorKind.Validation, "Select a saved host for this panel."));
        var reviewHosts = !delete && panel.Hosts.Count > 0;
        var admission = reviewHosts ? references.BeginUse(panel.Hosts.Keys.Select(id =>
            (new SshProfileId(id), new ProfileReference(ProfileReferenceKind.MonitorPanel, panel.Id, panel.Name))).ToArray()) : null;
        if (admission is { Succeeded: false }) return OperationResult.Failure(admission.Error!);
        using var pending = admission?.Value;
        await _writes.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (reviewHosts)
            {
                var savedHosts = await hosts.ListAsync(token).ConfigureAwait(false);
                if (!savedHosts.Succeeded) return OperationResult.Failure(savedHosts.Error!);
                var missing = panel.Hosts.Keys.Except(savedHosts.Value!.Select(host => host.Id.Value)).ToArray();
                if (missing.Length > 0)
                    return OperationResult.Failure(new(SshErrorKind.Validation, "Monitor panel references a missing host.", string.Join(", ", missing)));
            }
            var saved = await store.SaveAsync(panel, delete, token).ConfigureAwait(false);
            if (!saved.Succeeded) return OperationResult.Failure(saved.Error!);
            await ReconcileAsync(saved.Value!).ConfigureAwait(false);
            return OperationResult.Success();
        }
        finally { _writes.Release(); }
    }
    private static bool Valid(double value) => double.IsFinite(value) && value is >= 0 and <= 100;

    private async Task ReconcileAsync(List<MonitorPanel> panels)
    {
        var active = panels.Where(p => !p.Paused).SelectMany(p => p.Hosts.Keys).ToHashSet();
        List<(CancellationTokenSource Stop, Task Task)> removed = [];
        lock (_gate)
        {
            _panels = panels;
            foreach (var key in _panelSamples.Keys.Where(key => !panels.Any(p => p.Id == key.Panel && p.Hosts.ContainsKey(key.Host))).ToArray()) { _panelSamples.Remove(key); _trends.Remove(key); _successful.Remove(key); }
            if (_stopping) return;
            foreach (var key in _alarms.Keys.Where(key => !panels.Any(p => p.Id == key.Panel && !p.Paused && p.Hosts.ContainsKey(key.Host))).ToArray())
                _alarms.Remove(key);
            foreach (var host in _workers.Keys.Except(active).ToArray())
            {
                removed.Add(_workers[host]);
                _workers.Remove(host); _wake.Remove(host); _interactive.Remove(host);
            }
            foreach (var host in active.Except(_workers.Keys))
            {
                var cancel = new CancellationTokenSource();
                var wake = new SemaphoreSlim(0, 1); _wake[host] = wake;
                _workers[host] = (cancel, Task.Run(() => CollectAsync(host, wake, cancel.Token)));
            }
        }
        await StopWorkersAsync(removed).ConfigureAwait(false);
    }
    private static async Task StopWorkersAsync(IEnumerable<(CancellationTokenSource Stop, Task Task)> workers)
    {
        var list = workers.ToArray();
        foreach (var w in list) w.Stop.Cancel();
        try { await Task.WhenAll(list.Select(w => w.Task)).ConfigureAwait(false); }
        finally { foreach (var w in list) w.Stop.Dispose(); }
    }
    private async Task CollectAsync(Guid id, SemaphoreSlim wake, CancellationToken token)
    {
        ILinuxMonitorSession? session = null;
        ConnectionRoute? activeRoute = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                bool interactive; lock (_gate) interactive = _interactive.Remove(id);
                using var background = interactive ? null : new AtomSSH.Core.Credentials.BackgroundAuthentication();
                HostSample sample;
                try
                {
                    if (session is null)
                    {
                        var host = await hosts.GetAsync(new SshProfileId(id), token).ConfigureAwait(false);
                        if (host.Value is null) sample = Error(host.Error ?? new(SshErrorKind.Validation, "Host no longer exists."));
                        else
                        {
                            var route = await planner.PlanAsync(new(host.Value), token).ConfigureAwait(false);
                            activeRoute = route.Value;
                            var opened = route.Succeeded ? await source.OpenAsync(host.Value, route.Value!, token).ConfigureAwait(false)
                                : OperationResult<ILinuxMonitorSession>.Failure(route.Error!);
                            session = opened.Value;
                            sample = session is null ? Error(opened.Error!) : await session.SampleAsync(token).ConfigureAwait(false);
                        }
                    }
                    else sample = await session.SampleAsync(token).ConfigureAwait(false);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                { sample = Error(new(SshErrorKind.Network, SshErrorRedactor.RedactDetail(ex.Message) ?? "Collection failed.")); }
                if (activeRoute is not null)
                {
                    var check = await diagnostics.DiagnoseAsync(activeRoute, token).ConfigureAwait(false);
                    sample = sample with { Reachability = check.Value?.Observation };
                }
                if (sample.Error is not null) { session?.Dispose(); session = null; }
                int seconds;
                lock (_gate) seconds = _panels.Where(p => !p.Paused && p.Hosts.ContainsKey(id)).Select(p => p.IntervalSeconds).DefaultIfEmpty(10).Min();
                lock (_gate) { if (!token.IsCancellationRequested && _workers.ContainsKey(id)) Observe(id, sample); }
                await wake.WaitAsync(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { session?.Dispose(); wake.Dispose(); }
    }
    private static HostSample Error(SshError error) => new(DateTimeOffset.UtcNow, new Dictionary<string, double>(), error);
    private void Observe(Guid id, HostSample sample)
    {
        _samples.TryGetValue(id, out var previous);
        _samples[id] = sample;

        if (sample.Error is { } error && previous?.Error?.Summary != error.Summary)
            Add(new(sample.Time, id, null, "Monitor", error.Summary));
        foreach (var p in _panels.Where(p => !p.Paused && p.Hosts.ContainsKey(id)))
        {
            _panelSamples[(p.Id, id)] = sample;
            if (sample.Error is null && sample.Metrics.Count > 0) _successful[(p.Id, id)] = sample.Time;
            if (sample.Metrics.TryGetValue("CPU %", out var cpu))
            {
                if (!_trends.TryGetValue((p.Id, id), out var values)) _trends[(p.Id, id)] = values = new();
                values.Enqueue(cpu); while (values.Count > 10) values.Dequeue();
            }
            foreach (var (metric, value) in sample.Metrics.Where(pair => pair.Key.Contains('%')))
            {
                var key = (p.Id, id, metric);
                if (!_alarms.TryGetValue(key, out var alarm)) _alarms[key] = alarm = new();
                var high = value > (p.Hosts[id] ?? p.DefaultThreshold);
                if (high) { alarm.High++; alarm.Normal = 0; }
                else { alarm.Normal++; alarm.High = 0; }
                if (!alarm.Active && alarm.High >= 3 || alarm.Active && alarm.Normal >= 2)
                {
                    alarm.Active = high;
                    Add(new(sample.Time, id, p.Id, high ? "Alert" : "Recovered", $"{metric} · {value:F1}"));
                }
            }
        }
    }
    public void RecordUserFailure(SshProfileId id, SshError error)
    {
        lock (_gate) Add(new(DateTimeOffset.UtcNow, id.Value, null, "User", error.Kind + " · " + error.Summary));
    }
    private void Add(MonitorEvent item) { _events.Enqueue(item); while (_events.Count > 500) _events.Dequeue(); }
    public async ValueTask DisposeAsync()
    {
        await _writes.WaitAsync().ConfigureAwait(false);
        try
        {
            (CancellationTokenSource Stop, Task Task)[] jobs;
            lock (_gate) { _stopping = true; jobs = _workers.Values.ToArray(); _workers.Clear(); _wake.Clear(); _interactive.Clear(); }
            await StopWorkersAsync(jobs).ConfigureAwait(false);
        }
        finally { _writes.Release(); }
    }
}
