using System.Text.Json;
using System.Security.Cryptography;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Storage;

namespace AtomSSH.Infrastructure.Credentials;

public sealed class LocalCredentialStore : ICredentialStore, ICredentialResolver, IVaultAccess, IPrivateKeyPassphraseStore, IDisposable
{
    private readonly JsonFileStore<List<CredentialMetadata>> _metadataStore;
    private readonly JsonFileStore<List<EncryptedCredentialSecret>> _secretStore;
    private readonly VaultSecretProtector _protector;

    private readonly IVaultInteraction? _interaction;
    private readonly string _root;
    private string ResetMarker => Path.Combine(_root, "vault-reset.pending");

    private async Task<FileStream> EnterAsync(CancellationToken token)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "vault-operation.lock");
        FileStream lease;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { lease = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); break; }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33 or 11 or 35) { await Task.Delay(25, token).ConfigureAwait(false); }
        }
        try
        {
            if (File.Exists(ResetMarker))
            {
                var repaired = await FinishResetAsync().ConfigureAwait(false);
                if (!repaired.Succeeded) throw new IOException(repaired.Error!.Summary);
            }
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }

    private async Task<OperationResult> FinishResetAsync()
    {
        var saved = await _secretStore.WriteAsync([], CancellationToken.None).ConfigureAwait(false);
        if (!saved.Succeeded) return saved;
        saved = await _metadataStore.WriteAsync([], CancellationToken.None).ConfigureAwait(false);
        if (!saved.Succeeded) return saved;
        _protector.Reset();
        File.Delete(ResetMarker);
        return OperationResult.Success();
    }

    public async Task<OperationResult<bool>> HasMaterialAsync(CredentialRef id, CancellationToken token)
    {
        using var exclusive = await EnterAsync(token).ConfigureAwait(false);
        var rows = await _secretStore.ReadAsync([], token).ConfigureAwait(false);
        return rows.Succeeded ? OperationResult<bool>.Success(rows.Value!.Any(r => r.Ref == id)) : OperationResult<bool>.Failure(rows.Error!);
    }
    public bool Protected => _protector.Protected;
    public bool Locked => _protector.Locked;
    public void Lock() => _protector.Lock();
    public void Dispose() => Lock();
    public OperationResult Unlock(string password) => _protector.Unlock(password);
    public async Task<OperationResult> ChangePasswordAsync(string? password, CancellationToken token)
    {
        using var exclusive = await EnterAsync(token).ConfigureAwait(false);
        if (password is not null)
        {
            var rows = await _secretStore.ReadAsync([], token).ConfigureAwait(false);
            if (!rows.Succeeded) return OperationResult.Failure(rows.Error!);
            foreach (var row in rows.Value!.Where(r => r.FormatVersion == 1))
            {
                var migration = await ResolveCoreAsync(row.Ref, token).ConfigureAwait(false);
                if (!migration.Succeeded) return OperationResult.Failure(migration.Error!);
                await migration.Value!.DisposeAsync().ConfigureAwait(false);
            }
        }
        return await Task.Run(() => _protector.ChangePassword(password), token).ConfigureAwait(false);
    }
    public async Task<OperationResult> RebuildAsync(IReadOnlyCollection<CredentialRef> reviewed, CancellationToken token)
    {
        using var exclusive = await EnterAsync(token).ConfigureAwait(false);
        var current = await _metadataStore.ReadAsync([], token).ConfigureAwait(false);
        if (!current.Succeeded) return OperationResult.Failure(current.Error!);
        if (!current.Value!.Select(c => c.Ref).ToHashSet().SetEquals(reviewed))
            return OperationResult.Failure(new(SshErrorKind.Validation, "Credential list changed. Review it again."));
        // Publish the reset decision before clearing either file. Reopen can finish an interrupted reset.
        using (var marker = new FileStream(ResetMarker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            marker.Flush(flushToDisk: true);
        return await FinishResetAsync().ConfigureAwait(false);
    }
    private async Task<bool> AllowAccessAsync(CancellationToken token) =>
        !Locked || !BackgroundAuthentication.IsBackground && _interaction is not null && await _interaction.RequestUnlockAsync(token).ConfigureAwait(false) && !Locked;

    public LocalCredentialStore(AtomSshDataDirectory directory, IVaultInteraction? interaction = null)
    {
        _root = directory.RootPath;
        _interaction = interaction;
        _protector = new VaultSecretProtector(directory.RootPath);
        _metadataStore = new JsonFileStore<List<CredentialMetadata>>(directory.CredentialMetadataFile);
        _secretStore = new JsonFileStore<List<EncryptedCredentialSecret>>(directory.CredentialSecretsFile);
    }

    public async Task<OperationResult<IReadOnlyList<CredentialMetadata>>> ListAsync(CancellationToken cancellationToken)
    {
        using var exclusive = await EnterAsync(cancellationToken).ConfigureAwait(false);
        var result = await _metadataStore.ReadAsync([], cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded) return OperationResult<IReadOnlyList<CredentialMetadata>>.Failure(result.Error!);
        var entries = result.Value!;
        if (entries.Any(row => row.RequiresPassphrase))
        {
            var secrets = await _secretStore.ReadAsync([], cancellationToken).ConfigureAwait(false);
            if (!secrets.Succeeded) return OperationResult<IReadOnlyList<CredentialMetadata>>.Failure(secrets.Error!);
            var remembered = secrets.Value!.Where(row => row.HasRememberedPassphrase).Select(row => row.Ref).ToHashSet();
            entries = entries.Select(row => remembered.Contains(row.Ref) ? row with { RequiresPassphrase = false } : row).ToList();
        }
        return OperationResult<IReadOnlyList<CredentialMetadata>>.Success(entries);
    }

    public async Task<OperationResult> SaveAsync(CredentialMetadata metadata, CancellationToken cancellationToken)
    {
        using var exclusive = await EnterAsync(cancellationToken).ConfigureAwait(false);
        return await SaveMetadataAsync(metadata, cancellationToken).ConfigureAwait(false);
    }
    private async Task<OperationResult> SaveMetadataAsync(CredentialMetadata metadata, CancellationToken cancellationToken)
    {
        return await _metadataStore.UpdateAsync(
            new List<CredentialMetadata>(),
            list =>
            {
                list.RemoveAll(item => item.Ref == metadata.Ref);
                list.Add(metadata);
                return OperationResult<List<CredentialMetadata>>.Success(list);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult> SaveAsync(
        CredentialMetadata metadata,
        CredentialMaterial material,
        CancellationToken cancellationToken)
    {
        if (!await AllowAccessAsync(cancellationToken).ConfigureAwait(false)) return OperationResult.Failure(new(SshErrorKind.Authentication, "Keychain locked."));
        using var exclusive = await EnterAsync(cancellationToken).ConfigureAwait(false);
        if (metadata.Kind != material.Kind)
        {
            return OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "Credential metadata kind does not match credential material kind.",
                $"metadata={metadata.Kind}; material={material.Kind}"));
        }

        var saved = await WriteMaterialAsync(metadata.Ref, material, cancellationToken).ConfigureAwait(false);
        return saved.Succeeded ? await SaveMetadataAsync(metadata, cancellationToken).ConfigureAwait(false) : saved;
    }

    public async Task<OperationResult> RememberAsync(CredentialLease original, string passphrase, CancellationToken token)
    {
        if (original.Material is not PrivateKeyCredentialMaterial expected || string.IsNullOrEmpty(passphrase))
            return OperationResult.Failure(new(SshErrorKind.Validation, "A private key and its verified passphrase are required."));
        if (!await AllowAccessAsync(token).ConfigureAwait(false)) return OperationResult.Failure(new(SshErrorKind.Authentication, "Keychain locked."));
        using var exclusive = await EnterAsync(token).ConfigureAwait(false);
        var metadata = await _metadataStore.ReadAsync([], token).ConfigureAwait(false);
        if (!metadata.Succeeded) return OperationResult.Failure(metadata.Error!);
        if (!metadata.Value!.Any(row => row.Ref == original.Ref && row.Kind == expected.Kind))
            return OperationResult.Failure(new(SshErrorKind.Validation, "The credential changed. Reconnect to use its current key."));
        var current = await ResolveCoreAsync(original.Ref, token).ConfigureAwait(false);
        if (!current.Succeeded) return OperationResult.Failure(current.Error!);
        await using var lease = current.Value!;
        var updated = expected with { Passphrase = passphrase };
        if (lease.Material == updated) return OperationResult.Success();
        if (lease.Material != expected)
            return OperationResult.Failure(new(SshErrorKind.Validation, "The credential changed. Reconnect to use its current key."));
        // The phrase and its availability flag become visible in the same atomic file replacement.
        return await WriteMaterialAsync(original.Ref, updated, token).ConfigureAwait(false);
    }

    private async Task<OperationResult> WriteMaterialAsync(CredentialRef reference, CredentialMaterial material, CancellationToken cancellationToken)
    {
        var payload = ToSecretPayload(material);
        if (!payload.Succeeded || payload.Value is null)
        {
            return OperationResult.Failure(payload.Error!);
        }

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(payload.Value);
        OperationResult<byte[]> protectedData;
        try
        {
            protectedData = await Task.Run(() => _protector.Protect(plaintext, reference, material.Kind),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
        if (!protectedData.Succeeded || protectedData.Value is null)
        {
            return OperationResult.Failure(protectedData.Error!);
        }

        var protectedPayload = Convert.ToBase64String(protectedData.Value);
        return await _secretStore.UpdateAsync(
            new List<EncryptedCredentialSecret>(),
            secrets =>
            {
                secrets.RemoveAll(item => item.Ref == reference);
                secrets.Add(new EncryptedCredentialSecret(
                    reference,
                    material.Kind,
                    protectedPayload,
                    DateTimeOffset.UtcNow, FormatVersion: 2,
                    HasRememberedPassphrase: material is PrivateKeyCredentialMaterial { Passphrase.Length: > 0 }));
                return OperationResult<List<EncryptedCredentialSecret>>.Success(secrets);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult> DeleteAsync(CredentialRef credentialRef, CancellationToken cancellationToken)
    {
        using var exclusive = await EnterAsync(cancellationToken).ConfigureAwait(false);
        var saveMetadata = await _metadataStore.UpdateAsync(
            new List<CredentialMetadata>(),
            list =>
            {
                list.RemoveAll(item => item.Ref == credentialRef);
                return OperationResult<List<CredentialMetadata>>.Success(list);
            },
            cancellationToken).ConfigureAwait(false);
        if (!saveMetadata.Succeeded)
        {
            return saveMetadata;
        }

        return await _secretStore.UpdateAsync(
            new List<EncryptedCredentialSecret>(),
            secrets =>
            {
                secrets.RemoveAll(item => item.Ref == credentialRef);
                return OperationResult<List<EncryptedCredentialSecret>>.Success(secrets);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<CredentialLease>> ResolveAsync(
        CredentialRef credentialRef,
        CancellationToken cancellationToken)
    {
        if (!await AllowAccessAsync(cancellationToken).ConfigureAwait(false)) return OperationResult<CredentialLease>.Failure(new(SshErrorKind.Authentication, "Keychain locked."));
        using var exclusive = await EnterAsync(cancellationToken).ConfigureAwait(false);
        return await ResolveCoreAsync(credentialRef, cancellationToken).ConfigureAwait(false);
    }
    private async Task<OperationResult<CredentialLease>> ResolveCoreAsync(CredentialRef credentialRef, CancellationToken cancellationToken)
    {
        var secrets = await _secretStore.ReadAsync(new List<EncryptedCredentialSecret>(), cancellationToken)
            .ConfigureAwait(false);
        if (!secrets.Succeeded)
        {
            return OperationResult<CredentialLease>.Failure(secrets.Error!);
        }

        var secret = secrets.Value!.FirstOrDefault(item => item.Ref == credentialRef);
        if (secret is null)
        {
            return OperationResult<CredentialLease>.Failure(new SshError(
                SshErrorKind.Configuration,
                "Credential secret was not found.",
                credentialRef.Value.ToString()));
        }

        byte[] protectedData;
        try
        {
            protectedData = Convert.FromBase64String(secret.ProtectedPayload);
        }
        catch (FormatException exception)
        {
            return OperationResult<CredentialLease>.Failure(new SshError(
                SshErrorKind.Configuration,
                "Credential secret payload is invalid.",
                exception.Message));
        }

        var plaintext = await Task.Run(() => secret.FormatVersion switch
        {
            1 => new WindowsDpapiSecretProtector().Unprotect(protectedData),
            2 => _protector.Unprotect(protectedData, secret.Ref, secret.Kind),
            _ => OperationResult<byte[]>.Failure(new SshError(SshErrorKind.Configuration, "Unknown credential format."))
        }, cancellationToken).ConfigureAwait(false);
        if (!plaintext.Succeeded || plaintext.Value is null)
        {
            return OperationResult<CredentialLease>.Failure(plaintext.Error!);
        }

        try
        {
            var payload = JsonSerializer.Deserialize<CredentialSecretPayload>(plaintext.Value);
            if (payload is null || payload.Kind != secret.Kind)
            {
                return OperationResult<CredentialLease>.Failure(new SshError(
                    SshErrorKind.Configuration,
                    "Credential secret payload is empty."));
            }

            var material = FromSecretPayload(payload);
            if (!material.Succeeded || material.Value is null)
            {
                return OperationResult<CredentialLease>.Failure(material.Error!);
            }

            if (secret.FormatVersion == 1)
            {
                var migration = await MigrateLegacyAsync(secret, plaintext.Value, cancellationToken).ConfigureAwait(false);
                if (!migration.Succeeded)
                    return OperationResult<CredentialLease>.Failure(migration.Error!);
            }
            return OperationResult<CredentialLease>.Success(new CredentialLease(
                credentialRef,
                material.Value,
                DateTimeOffset.UtcNow));
        }
        catch (JsonException exception)
        {
            return OperationResult<CredentialLease>.Failure(new SshError(
                SshErrorKind.Configuration,
                "Credential secret payload could not be read.",
                SshErrorRedactor.RedactDetail(exception.Message)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext.Value);
        }
    }

    private async Task<OperationResult> MigrateLegacyAsync(EncryptedCredentialSecret old, byte[] plaintext, CancellationToken token)
    {
        var encrypted = await Task.Run(() => _protector.Protect(plaintext, old.Ref, old.Kind), token).ConfigureAwait(false);
        if (!encrypted.Succeeded)
            return OperationResult.Failure(encrypted.Error!);
        return await _secretStore.UpdateAsync([], entries =>
        {
            var index = entries.IndexOf(old);
            if (index >= 0)
                entries[index] = old with { FormatVersion = 2, ProtectedPayload = Convert.ToBase64String(encrypted.Value!) };
            return OperationResult<List<EncryptedCredentialSecret>>.Success(entries);
        }, token).ConfigureAwait(false);
    }

    private static OperationResult<CredentialSecretPayload> ToSecretPayload(CredentialMaterial material)
    {
        return material switch
        {
            PasswordCredentialMaterial password => OperationResult<CredentialSecretPayload>.Success(new CredentialSecretPayload(
                CredentialKind.Password,
                password.Password,
                null,
                null)),
            PrivateKeyCredentialMaterial privateKey => OperationResult<CredentialSecretPayload>.Success(new CredentialSecretPayload(
                privateKey.Kind,
                null,
                privateKey.PrivateKeyPem,
                privateKey.Passphrase)),
            KeyboardInteractiveCredentialMaterial keyboard => OperationResult<CredentialSecretPayload>.Success(new CredentialSecretPayload(
                CredentialKind.KeyboardInteractive,
                null,
                null,
                null,
                keyboard.Responses.ToDictionary(pair => pair.Key, pair => pair.Value),
                keyboard.DefaultResponse)),
            AgentCredentialMaterial => OperationResult<CredentialSecretPayload>.Success(new CredentialSecretPayload(
                CredentialKind.Agent,
                null,
                null,
                null,
                null,
                null)),
            _ => OperationResult<CredentialSecretPayload>.Failure(new SshError(
                SshErrorKind.Validation,
                "Unsupported credential material.",
                material.Kind.ToString()))
        };
    }

    private static OperationResult<CredentialMaterial> FromSecretPayload(CredentialSecretPayload payload)
    {
        return payload.Kind switch
        {
            CredentialKind.Password when payload.Password is not null =>
                OperationResult<CredentialMaterial>.Success(new PasswordCredentialMaterial(payload.Password)),
            CredentialKind.PrivateKey when payload.PrivateKeyPem is not null =>
                OperationResult<CredentialMaterial>.Success(new PrivateKeyCredentialMaterial(payload.PrivateKeyPem, null) with { Passphrase = payload.Passphrase }),
            CredentialKind.PrivateKeyWithPassphrase when payload.PrivateKeyPem is not null =>
                OperationResult<CredentialMaterial>.Success(new PrivateKeyCredentialMaterial(
                    payload.PrivateKeyPem,
                    payload.Passphrase)),
            CredentialKind.KeyboardInteractive =>
                OperationResult<CredentialMaterial>.Success(new KeyboardInteractiveCredentialMaterial(
                    payload.KeyboardInteractiveResponses ?? new Dictionary<string, string>(),
                    payload.KeyboardInteractiveDefaultResponse)),
            CredentialKind.Agent =>
                OperationResult<CredentialMaterial>.Success(new AgentCredentialMaterial()),
            _ => OperationResult<CredentialMaterial>.Failure(new SshError(
                SshErrorKind.Configuration,
                "Credential secret payload does not match its credential kind.",
                payload.Kind.ToString()))
        };
    }
}

public sealed record EncryptedCredentialSecret(
    CredentialRef Ref,
    CredentialKind Kind,
    string ProtectedPayload,
    DateTimeOffset UpdatedAt,
    int FormatVersion = 1, bool HasRememberedPassphrase = false);

public sealed record CredentialSecretPayload(
    CredentialKind Kind,
    string? Password,
    string? PrivateKeyPem,
    string? Passphrase,
    Dictionary<string, string>? KeyboardInteractiveResponses = null,
    string? KeyboardInteractiveDefaultResponse = null)
{
    public override string ToString() => $"Credential payload ({Kind})";
}
