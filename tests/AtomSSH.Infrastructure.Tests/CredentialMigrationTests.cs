using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Credentials;

namespace AtomSSH.Infrastructure.Tests;

public sealed class CredentialMigrationTests
{
    [WindowsFact]
    public async Task LegacyEntryMigratesWithSameReferenceAndRejectsAChangedIdentity()
    {
        var folder = Directory.CreateTempSubdirectory("AtomSSH.LegacyVault-");
        try
        {
            var directory = new AtomSshDataDirectory(folder.FullName);
            var reference = CredentialRef.New();
            var store = new LocalCredentialStore(directory);
            var metadata = new CredentialMetadata(reference, CredentialKind.Password, "Build");
            await store.SaveAsync(metadata, CancellationToken.None);
            var oldPayload = JsonSerializer.SerializeToUtf8Bytes(
                new CredentialSecretPayload(CredentialKind.Password, "migration-test-only", null, null));
            var legacy = ProtectedData.Protect(oldPayload, null, DataProtectionScope.CurrentUser);
            CryptographicOperations.ZeroMemory(oldPayload);
            await File.WriteAllTextAsync(directory.CredentialSecretsFile, JsonSerializer.Serialize(new[]
            {
                new { Ref = reference, Kind = CredentialKind.Password, ProtectedPayload = Convert.ToBase64String(legacy), UpdatedAt = DateTimeOffset.UtcNow }
            }));

            var first = await store.ResolveAsync(reference, CancellationToken.None);
            Assert.True(first.Succeeded);
            await first.Value!.DisposeAsync();
            var migrated = JsonNode.Parse(await File.ReadAllTextAsync(directory.CredentialSecretsFile))!;
            var entry = migrated["Data"]![0]!;
            Assert.Equal(2, (int)entry["FormatVersion"]!);
            var reopened = new LocalCredentialStore(directory);
            var second = await reopened.ResolveAsync(reference, CancellationToken.None);
            Assert.True(second.Succeeded);
            await using var lease = second.Value!;
            Assert.Equal("migration-test-only", Assert.IsType<PasswordCredentialMaterial>(lease.Material).Password);

            var changed = CredentialRef.New();
            entry["Ref"] = JsonSerializer.SerializeToNode(changed);
            await File.WriteAllTextAsync(directory.CredentialSecretsFile, migrated.ToJsonString());
            Assert.False((await reopened.ResolveAsync(changed, CancellationToken.None)).Succeeded);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
                Skip = "The source credential format requires Windows DPAPI.";
        }
    }
}
