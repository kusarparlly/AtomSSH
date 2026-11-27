using AtomSSH.Core.Network;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;

namespace AtomSSH.Core.Monitoring;

public sealed record MonitorPanel(Guid Id, string Name, bool Paused, double DefaultThreshold,
    Dictionary<Guid, double?> Hosts, int IntervalSeconds = 10);
public sealed record HostSample(DateTimeOffset Time, IReadOnlyDictionary<string, double> Metrics, SshError? Error = null, EndpointObservation? Reachability = null);
public sealed record MonitorEvent(DateTimeOffset Time, Guid Host, Guid? Panel, string Source, string Message);

public interface IMonitorPanelStore
{
    Task<OperationResult<List<MonitorPanel>>> ReadAsync(CancellationToken token);
    Task<OperationResult<List<MonitorPanel>>> SaveAsync(MonitorPanel panel, bool delete, CancellationToken token);
}

public interface ILinuxMonitorSession : IDisposable
{
    Task<HostSample> SampleAsync(CancellationToken token);
}

public interface ILinuxMonitorSource
{
    string CollectionCommand { get; }
    Task<OperationResult<ILinuxMonitorSession>> OpenAsync(SshProfile host, ConnectionRoute route, CancellationToken token);
}
