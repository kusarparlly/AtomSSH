using AtomSSH.Core.Credentials;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Core.Profiles;

public sealed record SshProfile(
    SshProfileId Id,
    string Name,
    SshEndpoint Endpoint,
    string UserName,
    SshAuthMethod AuthMethod,
    CredentialRef? CredentialRef,
    SshProfileGroup? Group,
    TerminalProfile? TerminalProfile,
    SshProfileId? JumpHostProfileId = null,
    string? Notes = null, string? Tags = null);

public sealed record SshEndpoint(HostName Host, int Port);

public sealed record SshProfileGroup(string Name, Guid? Id = null);

public interface IProfileGroupRepository
{
    Task<AtomSSH.Core.Results.OperationResult<List<SshProfileGroup>>> ListAsync(CancellationToken token);
    Task<AtomSSH.Core.Results.OperationResult> SaveAsync(SshProfileGroup group, CancellationToken token);
    Task<AtomSSH.Core.Results.OperationResult> RenameAsync(SshProfileGroup expected, string name, CancellationToken token);
    Task<AtomSSH.Core.Results.OperationResult> RemoveAsync(SshProfileGroup group, CancellationToken token);
}

public enum SshAuthMethod
{
    Password,
    PrivateKey,
    PrivateKeyWithPassphrase,
    KeyboardInteractive,
    Agent
}
