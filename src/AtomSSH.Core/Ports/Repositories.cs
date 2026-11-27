using AtomSSH.Core.CommandSnippets;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.ImportExport;
using AtomSSH.Core.Network;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Settings;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Core.Ports;

public interface ISshProfileRepository
{
    Task<OperationResult<SshProfile?>> GetAsync(SshProfileId id, CancellationToken cancellationToken);

    Task<OperationResult<IReadOnlyList<SshProfile>>> ListAsync(CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(SshProfile profile, CancellationToken cancellationToken);

    async Task<OperationResult> SaveManyAsync(IReadOnlyList<SshProfile> profiles, CancellationToken token)
    {
        foreach (var profile in profiles)
        {
            var result = await SaveAsync(profile, token).ConfigureAwait(false);
            if (!result.Succeeded) return result;
        }
        return OperationResult.Success();
    }

    /// <summary>Remove the profile and its outgoing proxy binding in the same commit.</summary>
    Task<OperationResult> DeleteAsync(SshProfileId id, CancellationToken cancellationToken);
}

public interface IApplicationSettingsRepository
{
    Task<OperationResult<ApplicationSettings>> GetAsync(CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(ApplicationSettings settings, CancellationToken cancellationToken);
}

public interface IHostKeyTrustStore
{
    Task<OperationResult<KnownHostEntry?>> FindAsync(HostName host, int port, CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(KnownHostEntry entry, CancellationToken cancellationToken);

    Task<OperationResult<KnownHostEntry>> ConfirmAsync(HostKeyObservation observation, CancellationToken cancellationToken);
}

public interface ITransferTaskStore
{
    Task<OperationResult<IReadOnlyList<SftpTransferTask>>> ListSftpAsync(CancellationToken cancellationToken);

    Task<OperationResult<IReadOnlyList<RemoteCopyTask>>> ListRemoteCopyAsync(CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(SftpTransferTask task, CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(RemoteCopyTask task, CancellationToken cancellationToken);
}

public interface ITransferStateStore
{
    async Task<OperationResult> ReplaceAsync(TransferProgress? expected, TransferProgress updated, CancellationToken token)
    {
        var rows = await ListAsync(token).ConfigureAwait(false);
        if (!rows.Succeeded || rows.Value!.FirstOrDefault(row => row.TaskId == updated.TaskId) != expected) return OperationResult.Failure(rows.Error ?? new(SshErrorKind.Validation, "Transfer state changed."));
        return await SaveAsync(updated, token).ConfigureAwait(false);
    }

    Task<OperationResult<IReadOnlyList<TransferProgress>>> ListAsync(CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(TransferProgress progress, CancellationToken cancellationToken);
}

public interface INetworkInventoryStore
{
    Task<OperationResult<IReadOnlyList<NetworkSpace>>> ListSpacesAsync(CancellationToken cancellationToken);

    Task<OperationResult<IReadOnlyList<NetworkNode>>> ListNodesAsync(Guid networkSpaceId, CancellationToken cancellationToken);

    Task<OperationResult> SaveSpaceAsync(NetworkSpace space, CancellationToken cancellationToken);

    Task<OperationResult> SaveNodeAsync(NetworkNode node, CancellationToken cancellationToken);

    Task<OperationResult> DeleteSpaceAsync(Guid networkSpaceId, CancellationToken cancellationToken);

    Task<OperationResult> DeleteNodeAsync(NetworkNodeId nodeId, CancellationToken cancellationToken);
}

public interface ICommandSnippetRepository
{
    Task<OperationResult<IReadOnlyList<CommandSnippet>>> ListAsync(CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(CommandSnippet snippet, CancellationToken cancellationToken);

    Task<OperationResult> DeleteAsync(CommandSnippetId id, CancellationToken cancellationToken);
}

public interface IPortForwardProfileRepository
{
    Task<OperationResult<IReadOnlyList<PortForwardProfile>>> ListAsync(CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(PortForwardProfile profile, CancellationToken cancellationToken);

    Task<OperationResult> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

public interface IVaultAccess
{
    Task<OperationResult<bool>> HasMaterialAsync(CredentialRef id, CancellationToken token);
    bool Protected { get; }
    bool Locked { get; }
    void Lock();
    OperationResult Unlock(string password);
    Task<OperationResult> ChangePasswordAsync(string? password, CancellationToken token);
    Task<OperationResult> RebuildAsync(IReadOnlyCollection<CredentialRef> reviewed, CancellationToken token);
}

public interface IVaultInteraction
{
    Task<bool> RequestUnlockAsync(CancellationToken token);
}

public interface ICredentialStore
{
    Task<OperationResult<IReadOnlyList<CredentialMetadata>>> ListAsync(CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(CredentialMetadata metadata, CancellationToken cancellationToken);

    Task<OperationResult> SaveAsync(CredentialMetadata metadata, CredentialMaterial material, CancellationToken cancellationToken);

    Task<OperationResult> DeleteAsync(CredentialRef credentialRef, CancellationToken cancellationToken);
}

public interface IImportExportService
{
    Task<OperationResult<ImportExportPackage>> ExportAsync(CancellationToken cancellationToken);

    Task<OperationResult<IReadOnlyList<ImportConflict>>> PreviewImportAsync(ImportExportPackage package, CancellationToken cancellationToken);

    Task<OperationResult<ImportResult>> ImportAsync(
        ImportExportPackage package,
        ImportOptions options,
        CancellationToken cancellationToken);
}
