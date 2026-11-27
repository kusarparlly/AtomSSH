using AtomSSH.Core.Credentials;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Credentials;

public sealed class CredentialAppService(ICredentialStore store, ISshProfileRepository? profiles = null, ISshSessionRuntime? sessions = null,
    ISftpBrowser? sftp = null, AtomSSH.Application.Transfers.TransferAppService? transfers = null, IPortForwardRuntime? forwarding = null,
    IVaultAccess? vault = null, AtomSSH.Core.Network.IProxyRepository? proxies = null)
{
    public Task<OperationResult<IReadOnlyList<CredentialMetadata>>> ListAsync(CancellationToken cancellationToken) =>
        store.ListAsync(cancellationToken);

    public async Task<OperationResult> RenameOrReplaceAsync(CredentialMetadata original, string name, string? password, CancellationToken token)
    {
        if (vault?.Locked == true || string.IsNullOrWhiteSpace(name)) return OperationResult.Failure(new(SshErrorKind.Validation, "Unlock the keychain and enter a credential name."));
        var list = await store.ListAsync(token).ConfigureAwait(false);
        if (!list.Succeeded || !list.Value!.Contains(original)) return OperationResult.Failure(list.Error ?? new(SshErrorKind.Validation, "Credential changed. Refresh first."));
        var next = original with { Name = name.Trim() };
        if (password is null) return await store.SaveAsync(next, token).ConfigureAwait(false);
        if (next.Kind != CredentialKind.Password || password.Length == 0) return OperationResult.Failure(new(SshErrorKind.Validation, "Select a password credential."));
        return await store.SaveAsync(next, new PasswordCredentialMaterial(password), token).ConfigureAwait(false);
    }
    public async Task<OperationResult<List<AtomSSH.Core.Profiles.SshProfile>>> ReferencesAsync(CredentialRef id, CancellationToken token)
    {
        if (profiles is null) return OperationResult<List<AtomSSH.Core.Profiles.SshProfile>>.Failure(new(SshErrorKind.Configuration, "Host library unavailable."));
        var hosts = await profiles.ListAsync(token).ConfigureAwait(false);
        if (!hosts.Succeeded) return OperationResult<List<AtomSSH.Core.Profiles.SshProfile>>.Failure(hosts.Error!);
        HashSet<Guid> indirect = [];
        if (proxies is not null)
        {
            var catalog = await proxies.ReadAsync(token).ConfigureAwait(false);
            if (!catalog.Succeeded) return OperationResult<List<AtomSSH.Core.Profiles.SshProfile>>.Failure(catalog.Error!);
            var proxyIds = catalog.Value!.Proxies.Where(p => p.Password == id).Select(p => p.Id).ToHashSet();
            indirect = catalog.Value.HostBindings.Where(pair => proxyIds.Contains(pair.Value)).Select(pair => pair.Key).ToHashSet();
        }
        return OperationResult<List<AtomSSH.Core.Profiles.SshProfile>>.Success(hosts.Value!.Where(h => h.CredentialRef == id || indirect.Contains(h.Id.Value)).ToList());
    }
    public async Task<OperationResult> DeleteReviewedAsync(CredentialRef id, IReadOnlyCollection<SshProfileId> reviewed, CancellationToken token)
    {
        if (vault?.Locked == true) return OperationResult.Failure(new(SshErrorKind.Authentication, "Unlock the keychain first."));
        var refs = await ReferencesAsync(id, token).ConfigureAwait(false);
        if (!refs.Succeeded) return OperationResult.Failure(refs.Error!);
        var used = refs.Value!.Select(h => h.Id).ToHashSet();
        if (!used.SetEquals(reviewed)) return OperationResult.Failure(new(SshErrorKind.Validation, "Host references changed. Review again."));
        var sessionRows = sessions is null ? null : await sessions.ListSnapshotsAsync(token).ConfigureAwait(false);
        var queue = transfers is null ? null : await transfers.ListQueueAsync(token).ConfigureAwait(false);
        var forwards = forwarding is null ? null : await forwarding.ListAsync(token).ConfigureAwait(false);
        if ((sessionRows?.Error ?? queue?.Error ?? forwards?.Error) is { } error) return OperationResult.Failure(error);
        if (used.Any(h => sftp?.IsInUse(h) == true) || sessionRows?.Value?.Any(s => used.Contains(s.ProfileId) && s.State == Core.Terminal.SshSessionState.Connected) == true
            || forwards?.Value?.Any(f => used.Contains(f.ProfileId) && f.State == Core.PortForwarding.PortForwardState.Running) == true
            || queue?.Value?.Any(i => (i.Progress.Status is Core.Transfers.TransferStatus.Pending or Core.Transfers.TransferStatus.Running or Core.Transfers.TransferStatus.Paused) &&
                (i.Transfer is { } t && used.Contains(t.ProfileId) || i.Copy is { } c && (used.Contains(c.SourceProfileId) || used.Contains(c.TargetProfileId)))) == true)
            return OperationResult.Failure(new(SshErrorKind.Validation, "A referenced host has an active session or transfer."));
        return await store.DeleteAsync(id, token).ConfigureAwait(false);
    }

    public async Task<OperationResult<CredentialMetadata>> ImportPrivateKeyAsync(string name, string pem, string? savedPassphrase, CancellationToken token, bool requiresPassphrase = false, string? fingerprint = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return OperationResult<CredentialMetadata>.Failure(new(SshErrorKind.Validation, "Enter a credential name."));
        var material = new PrivateKeyCredentialMaterial(pem, savedPassphrase);
        var metadata = new CredentialMetadata(CredentialRef.New(), material.Kind, name.Trim(), requiresPassphrase, fingerprint);
        var result = await store.SaveAsync(metadata, material, token).ConfigureAwait(false);
        return result.Succeeded ? OperationResult<CredentialMetadata>.Success(metadata) : OperationResult<CredentialMetadata>.Failure(result.Error!);
    }

    public async Task<OperationResult<CredentialMetadata>> CreatePasswordAsync(
        string name, string password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(password))
            return OperationResult<CredentialMetadata>.Failure(new SshError(
                SshErrorKind.Validation, "A credential name and password are required."));
        var metadata = new CredentialMetadata(CredentialRef.New(), CredentialKind.Password, name.Trim());
        var saved = await store.SaveAsync(metadata, new PasswordCredentialMaterial(password), cancellationToken)
            .ConfigureAwait(false);
        return saved.Succeeded
            ? OperationResult<CredentialMetadata>.Success(metadata)
            : OperationResult<CredentialMetadata>.Failure(saved.Error!);
    }
}
