using AtomSSH.Core.Network;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Profiles;

namespace AtomSSH.Infrastructure.NetworkInventory;

public sealed class JsonProxyRepository(AtomSshDataDirectory directory) : IProxyRepository
{
    private readonly JsonHostCatalog _store = new(directory);
    public async Task<OperationResult<ProxyCatalog>> ReadAsync(CancellationToken token)
    {
        var catalog = await _store.ReadAsync(token).ConfigureAwait(false);
        return catalog.Succeeded ? OperationResult<ProxyCatalog>.Success(catalog.Value!.ProxyCatalog) :
            OperationResult<ProxyCatalog>.Failure(catalog.Error!);
    }

    public Task<OperationResult> SaveAsync(ProxyProfile proxy, CancellationToken token) =>
        _store.UpdateAsync(hosts =>
        {
            var catalog = hosts.ProxyCatalog;
            if (proxy.Id == Guid.Empty || string.IsNullOrWhiteSpace(proxy.Name) || string.IsNullOrWhiteSpace(proxy.Host)
                || !Enum.IsDefined(proxy.Protocol) || proxy.Port is < 1 or > 65535 ||
                string.IsNullOrWhiteSpace(proxy.UserName) != (proxy.Password is null))
                return Invalid("Enter a proxy name, valid endpoint and matching authentication fields.");
            catalog.Proxies.RemoveAll(item => item.Id == proxy.Id);
            catalog.Proxies.Add(proxy);
            return OperationResult.Success();
        }, token);

    public Task<OperationResult> BindAsync(SshProfileId host, Guid? proxy, CancellationToken token) =>
        _store.UpdateAsync(hosts =>
        {
            var catalog = hosts.ProxyCatalog;
            if (!hosts.Profiles.Any(profile => profile.Id == host)) return Invalid("SSH profile no longer exists.");
            if (proxy is { } id)
            {
                if (!catalog.Proxies.Any(item => item.Id == id)) return Invalid("Proxy no longer exists.");
                catalog.HostBindings[host.Value] = id;
            }
            else catalog.HostBindings.Remove(host.Value);
            return OperationResult.Success();
        }, token);

    public Task<OperationResult> DeleteAsync(Guid proxy, Guid? replacement, IReadOnlyCollection<Guid> reviewedHosts, CancellationToken token) =>
        _store.UpdateAsync(hosts =>
        {
            var catalog = hosts.ProxyCatalog;
            if (replacement is { } id && (id == proxy || catalog.Proxies.All(item => item.Id != id)))
                return Invalid("Select another saved proxy.");
            var affected = catalog.HostBindings.Where(pair => pair.Value == proxy).Select(pair => pair.Key).ToHashSet();
            if (!affected.SetEquals(reviewedHosts)) return Invalid("Host references changed. Review them again.");
            foreach (var host in affected)
            {
                if (replacement is { } other) catalog.HostBindings[host] = other;
                else catalog.HostBindings.Remove(host);
            }
            catalog.Proxies.RemoveAll(item => item.Id == proxy);
            return OperationResult.Success();
        }, token);

    private static OperationResult Invalid(string message) =>
        OperationResult.Failure(new SshError(SshErrorKind.Validation, message));
}
