using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Storage;

namespace AtomSSH.Infrastructure.Profiles;

public sealed class JsonConnectionHistory(AtomSshDataDirectory directory) : IConnectionHistory
{
    private readonly JsonFileStore<List<ConnectionHistoryEntry>> _store = new(Path.Combine(directory.RootPath, "connection-history.json"));
    public Task<OperationResult> SaveAsync(ConnectionHistoryEntry entry, CancellationToken token) =>
        _store.UpdateAsync([], entries =>
        {
            entries.RemoveAll(row => row.Attempt == entry.Attempt);
            entries.Add(entry);
            return OperationResult<List<ConnectionHistoryEntry>>.Success(entries);
        }, token);
    public async Task<OperationResult<List<ConnectionHistoryEntry>>> ListAsync(Guid profile, CancellationToken token)
    {
        var result = await _store.ReadAsync([], token).ConfigureAwait(false);
        return result.Succeeded ? OperationResult<List<ConnectionHistoryEntry>>.Success(result.Value!.Where(row => row.Profile == profile)
            .OrderByDescending(row => row.StartedAt).ToList()) : result;
    }
}
