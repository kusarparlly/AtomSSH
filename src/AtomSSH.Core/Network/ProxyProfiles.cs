using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Core.Network;

public enum ProxyProtocol { Socks5, HttpConnect }

public sealed record ProxyProfile(Guid Id, string Name, ProxyProtocol Protocol, string Host, int Port,
    string? UserName = null, CredentialRef? Password = null);

public sealed record ProxyCatalog
{
    public List<ProxyProfile> Proxies { get; init; } = [];
    public Dictionary<Guid, Guid> HostBindings { get; init; } = [];
}

public interface IRouteConnectionTest
{
    Task<OperationResult> TestAsync(AtomSSH.Core.Profiles.SshProfile target, ConnectionRoute route, CancellationToken token);
}

public interface IProxyRepository
{
    Task<OperationResult<ProxyCatalog>> ReadAsync(CancellationToken token);
    Task<OperationResult> SaveAsync(ProxyProfile proxy, CancellationToken token);
    Task<OperationResult> BindAsync(SshProfileId host, Guid? proxy, CancellationToken token);
    Task<OperationResult> DeleteAsync(Guid proxy, Guid? replacement, IReadOnlyCollection<Guid> reviewedHosts, CancellationToken token);
}
