using AtomSSH.Core.Hosts;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Storage;

namespace AtomSSH.Infrastructure.HostKeys;

public sealed class JsonHostKeyTrustStore : IHostKeyTrustStore, IKnownHostCatalog
{
    private readonly JsonFileStore<List<KnownHostEntry>> _store;

    public JsonHostKeyTrustStore(AtomSshDataDirectory directory)
    {
        _store = new JsonFileStore<List<KnownHostEntry>>(directory.KnownHostsFile);
    }

    public async Task<OperationResult<KnownHostEntry?>> FindAsync(HostName host, int port, CancellationToken cancellationToken)
    {
        var entries = await ReadEntriesAsync(cancellationToken).ConfigureAwait(false);
        return !entries.Succeeded
            ? OperationResult<KnownHostEntry?>.Failure(entries.Error!)
            : OperationResult<KnownHostEntry?>.Success(entries.Value!.FirstOrDefault(entry => entry.Host == host && entry.Port == port));
    }

    public async Task<OperationResult> SaveAsync(KnownHostEntry entry, CancellationToken cancellationToken)
    {
        return await _store.UpdateAsync(
            new List<KnownHostEntry>(),
            list =>
            {
                list.RemoveAll(item => item.Host == entry.Host && item.Port == entry.Port);
                list.Add(entry);
                return OperationResult<List<KnownHostEntry>>.Success(list);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public Task<OperationResult<List<KnownHostEntry>>> ListAsync(CancellationToken token) => ReadEntriesAsync(token);
    public Task<OperationResult> ForgetAsync(KnownHostEntry expected, CancellationToken token) =>
        _store.UpdateAsync([], rows =>
        {
            if (!rows.Remove(expected)) return OperationResult<List<KnownHostEntry>>.Failure(new(SshErrorKind.Validation, "Trust record changed. Review it again."));
            return OperationResult<List<KnownHostEntry>>.Success(rows);
        }, token);

    private Task<OperationResult<List<KnownHostEntry>>> ReadEntriesAsync(CancellationToken cancellationToken)
    {
        return _store.ReadAsync(new List<KnownHostEntry>(), cancellationToken);
    }

    public async Task<OperationResult<KnownHostEntry>> ConfirmAsync(HostKeyObservation observation, CancellationToken cancellationToken)
    {
        KnownHostEntry? accepted = null;
        var saved = await _store.UpdateAsync([], list =>
        {
            var endpoint = observation.Endpoint;
            var index = list.FindIndex(entry => entry.Host == endpoint.Host && entry.Port == endpoint.Port);
            var current = index < 0 ? null : list[index];
            if (current != observation.Previous)
                return OperationResult<List<KnownHostEntry>>.Failure(new SshError(SshErrorKind.HostKey,
                    "The trust record changed. Review the fingerprints again.")
                    { HostKey = observation.WithCurrentTrustRecord(current) });
            var now = DateTimeOffset.UtcNow;
            var next = new KnownHostEntry(endpoint.Host, endpoint.Port, observation.KeyType,
                observation.Fingerprint, observation.Comparison == HostKeyComparison.Matches ? current!.FirstTrustedAt : now,
                now, HostKeyTrustDecision.Trusted);
            if (index < 0)
                list.Add(next);
            else
                list[index] = next;
            accepted = next;
            return OperationResult<List<KnownHostEntry>>.Success(list);
        }, cancellationToken).ConfigureAwait(false);
        return saved.Succeeded ? OperationResult<KnownHostEntry>.Success(accepted!)
            : OperationResult<KnownHostEntry>.Failure(saved.Error!);
    }
}
