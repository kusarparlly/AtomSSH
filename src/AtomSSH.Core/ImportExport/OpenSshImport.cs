using AtomSSH.Core.Hosts;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;

namespace AtomSSH.Core.ImportExport;

public sealed record OpenSshHost(string Alias, string Address, int Port, string User, string? IdentityFile, string? JumpHost);
public sealed record OpenSshKey(SshEndpoint Endpoint, string Type, HostKeyFingerprint Fingerprint);
public sealed record OpenSshPreview(List<OpenSshHost> Hosts, List<OpenSshKey> Keys, List<string> Skipped);

public interface IOpenSshReader
{
    OpenSshPreview Parse(string content, bool knownHosts, IReadOnlyList<SshEndpoint> knownEndpoints);
}
