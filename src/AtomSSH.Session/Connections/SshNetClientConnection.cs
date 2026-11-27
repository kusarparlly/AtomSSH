using Renci.SshNet;

namespace AtomSSH.Session.Connections;

internal sealed class SshNetClientConnection<TClient> : IDisposable
    where TClient : BaseClient
{
    private readonly List<IDisposable> _ownedResources;

    public SshNetClientConnection(TClient client, IEnumerable<IDisposable>? ownedResources = null)
    {
        Client = client;
        _ownedResources = ownedResources?.ToList() ?? [];
    }

    public TClient Client { get; }
    public string? Fingerprint { get; init; }

    public void Dispose()
    {
        List<Exception>? errors = null;
        try
        {
            Client.Dispose();
        }
        catch (Exception exception) { (errors ??= []).Add(exception); }

        for (var index = _ownedResources.Count - 1; index >= 0; index--)
        {
            try { _ownedResources[index].Dispose(); }
            catch (Exception exception) { (errors ??= []).Add(exception); }
        }
        if (errors is not null)
            throw new AggregateException("SSH connection cleanup failed.", errors);
    }
}
