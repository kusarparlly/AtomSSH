using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Network;

public sealed class ProxyAppService(IProxyRepository repository, IConnectionRoutePlanner planner, IRouteConnectionTest tester)
{
    public Task<OperationResult<ProxyCatalog>> ReadAsync(CancellationToken token) => repository.ReadAsync(token);
    public async Task<OperationResult> CopyReferenceAsync(SshProfileId source, SshProfileId target, CancellationToken token)
    {
        var catalog = await repository.ReadAsync(token).ConfigureAwait(false);
        if (!catalog.Succeeded) return OperationResult.Failure(catalog.Error!);
        return catalog.Value!.HostBindings.TryGetValue(source.Value, out var id)
            ? await repository.BindAsync(target, id, token).ConfigureAwait(false) : OperationResult.Success();
    }
    public Task<OperationResult> SaveAsync(ProxyProfile proxy, CancellationToken token) => repository.SaveAsync(proxy, token);
    public Task<OperationResult> BindAsync(SshProfileId host, Guid? proxy, CancellationToken token) => repository.BindAsync(host, proxy, token);
    public Task<OperationResult> DeleteAsync(Guid id, Guid? replacement, IReadOnlyCollection<Guid> reviewed, CancellationToken token) =>
        repository.DeleteAsync(id, replacement, reviewed, token);
    public async Task<OperationResult> TestAsync(SshProfile host, ProxyProfile? draft, CancellationToken token, ConnectionRoutePlanningRequest? request = null)
    {
        var route = await planner.PlanAsync(request ?? new(host), token).ConfigureAwait(false);
        if (!route.Succeeded) return OperationResult.Failure(route.Error!);
        return await tester.TestAsync(host, route.Value! with { Proxy = draft }, token).ConfigureAwait(false);
    }
}
