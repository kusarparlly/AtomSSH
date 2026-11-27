using AtomSSH.Core.Monitoring;
using AtomSSH.Core.Results;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Storage;

namespace AtomSSH.Infrastructure.Monitoring;

public sealed class JsonMonitorPanelStore(AtomSshDataDirectory directory) : IMonitorPanelStore
{
    private readonly JsonFileStore<List<MonitorPanel>> _store = new(Path.Combine(directory.RootPath, "monitor-panels.json"));
    public Task<OperationResult<List<MonitorPanel>>> ReadAsync(CancellationToken token) => _store.ReadAsync([], token);
    public async Task<OperationResult<List<MonitorPanel>>> SaveAsync(MonitorPanel panel, bool delete, CancellationToken token)
    {
        List<MonitorPanel>? committed = null;
        var result = await _store.UpdateAsync([], panels =>
        {
            panels.RemoveAll(existing => existing.Id == panel.Id);
            if (!delete) panels.Add(panel);
            committed = panels;
            return OperationResult<List<MonitorPanel>>.Success(panels);
        }, token).ConfigureAwait(false);
        return result.Succeeded ? OperationResult<List<MonitorPanel>>.Success(committed!) :
            OperationResult<List<MonitorPanel>>.Failure(result.Error!);
    }
}
