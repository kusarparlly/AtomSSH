using System.Text.Json;
using AtomSSH.Infrastructure;
using AtomSSH.Core.CommandSnippets;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.ImportExport;
using AtomSSH.Core.Hosts;
using AtomSSH.Infrastructure.HostKeys;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Settings;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.CommandSnippets;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Credentials;
using AtomSSH.Infrastructure.DependencyInjection;
using AtomSSH.Infrastructure.ImportExport;
using AtomSSH.Infrastructure.NetworkInventory;
using AtomSSH.Infrastructure.PortForwarding;
using AtomSSH.Infrastructure.Profiles;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Infrastructure.Tests;

public sealed class InfrastructureModuleTests : IDisposable
{
    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), "AtomSSH.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void AddAtomSSHInfrastructureReturnsSameServiceCollection()
    {
        var services = new ServiceCollection();

        var result = services.AddAtomSSHInfrastructure();

        Assert.Same(services, result);
        Assert.Equal("AtomSSH.Infrastructure", InfrastructureModule.Name);
    }

    [Fact]
    public void AddAtomSSHInfrastructureRegistersRepositoryPorts()
    {
        var services = new ServiceCollection();

        services.AddAtomSSHInfrastructure();

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ISshProfileRepository));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IApplicationSettingsRepository));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IHostKeyTrustStore));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ITransferTaskStore));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ITransferStateStore));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(INetworkInventoryStore));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ICommandSnippetRepository));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IPortForwardProfileRepository));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ICredentialStore));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ICredentialResolver));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IImportExportService));
    }

    [Fact]
    public async Task JsonApplicationSettingsRepositoryPersistsSettings()
    {
        var directory = CreateDirectory();
        var repository = new JsonApplicationSettingsRepository(directory);
        var settings = new ApplicationSettings("Dark", "utf-8", directory.LogsDirectory);

        var save = await repository.SaveAsync(settings, CancellationToken.None);
        var load = await repository.GetAsync(CancellationToken.None);

        Assert.True(save.Succeeded);
        Assert.True(load.Succeeded);
        Assert.Equal(settings, load.Value);
    }

    [Fact]
    public async Task CompetingFingerprintConfirmationsReturnThePersistedRecordForANewDecision()
    {
        var directory = CreateDirectory();
        var endpoint = new SshEndpoint(new("host.example"), 2222);
        var observations = new[] { "first", "second" }.Select(value =>
            new HostKeyObservation(Guid.NewGuid(), endpoint, "ssh-ed25519", new("SHA256", value), null)).ToArray();
        var results = await Task.WhenAll(observations.Select(observed =>
            new JsonHostKeyTrustStore(directory).ConfirmAsync(observed, CancellationToken.None)));
        var accepted = Assert.Single(results, result => result.Succeeded).Value!;
        var other = Array.FindIndex(results, result => !result.Succeeded);
        var revised = results[other].Error!.HostKey!;
        Assert.Equal(observations[other].WithCurrentTrustRecord(accepted), revised);
        Assert.Equal(HostKeyComparison.Changed, revised.Comparison);
        var reopened = new JsonHostKeyTrustStore(directory);
        Assert.Equal(accepted, (await reopened.FindAsync(endpoint.Host, endpoint.Port, CancellationToken.None)).Value);
        var retry = await reopened.ConfirmAsync(revised, CancellationToken.None);
        Assert.True(retry.Succeeded);
        Assert.Equal(revised.Fingerprint, retry.Value!.Fingerprint);
        Assert.Equal(retry.Value, (await reopened.FindAsync(endpoint.Host, endpoint.Port, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task LegacyTerminalDefaultsKeepTheirSourceAcrossUnrelatedSettingsSaves()
    {
        var directory = CreateDirectory();
        var repository = new JsonApplicationSettingsRepository(directory);
        var token = CancellationToken.None;
        await File.WriteAllTextAsync(directory.SettingsFile, """{"ThemeName":"Dark","DefaultEncoding":"gb18030","TerminalFontSize":14}""", token);
        var legacy = (await repository.GetAsync(token)).Value!;
        var before = Core.Terminal.TerminalChannelSettings.Resolve(null, legacy);
        Assert.Equal(Core.Terminal.TerminalSettingSource.Global, before.FontSize.Source);
        Assert.Equal(Core.Terminal.TerminalSettingSource.BuiltIn, before.FontFamily.Source);
        Assert.True((await repository.SaveAsync(legacy with { Language = "zh-CN" }, token)).Succeeded);
        var reopened = (await new JsonApplicationSettingsRepository(directory).GetAsync(token)).Value!;
        Assert.Equal(before, Core.Terminal.TerminalChannelSettings.Resolve(null, reopened));
        Assert.False((await repository.SaveAsync(reopened with { DefaultEncoding = "invalid-test-encoding" }, token)).Succeeded);
        Assert.Equal(reopened, (await repository.GetAsync(token)).Value);
    }

    [Fact]
    public async Task JsonSshProfileRepositoryPersistsProfiles()
    {
        var directory = CreateDirectory();
        var repository = new JsonSshProfileRepository(directory);
        var profile = new SshProfile(
            SshProfileId.New(),
            "prod",
            new SshEndpoint(new HostName("prod.internal"), 22),
            "ops",
            SshAuthMethod.Password,
            CredentialRef.New(),
            Group: null,
            TerminalProfile: null);

        var save = await repository.SaveAsync(profile, CancellationToken.None);
        var load = await repository.GetAsync(profile.Id, CancellationToken.None);
        var list = await repository.ListAsync(CancellationToken.None);

        Assert.True(save.Succeeded);
        Assert.True(load.Succeeded);
        Assert.Equal(profile, load.Value);
        Assert.Single(list.Value!);
    }

    [Fact]
    public async Task ConcurrentJumpReferenceAndDeletionCannotLeaveADanglingProfile()
    {
        var token = CancellationToken.None;
        var directory = CreateDirectory();
        var first = new JsonSshProfileRepository(directory);
        var second = new JsonSshProfileRepository(directory);
        var jump = CreateProfile(CredentialRef.New());
        var target = CreateProfile(jump.CredentialRef!.Value) with { JumpHostProfileId = jump.Id };
        // Import order can place the dependent host before its jump host.
        Assert.True((await first.SaveManyAsync([target, jump], token)).Succeeded);
        var denied = await second.DeleteAsync(jump.Id, token);
        Assert.Equal(target.Id.Value, Assert.Single(denied.Error!.DeletionReview!.References).Id);
        Assert.True((await first.SaveAsync(target with { JumpHostProfileId = null }, token)).Succeeded);
        var changes = await Task.WhenAll(second.DeleteAsync(jump.Id, token), first.SaveAsync(target, token));
        Assert.Single(changes, change => change.Succeeded);
        var survivor = (await second.GetAsync(jump.Id, token)).Value;
        var dependent = (await second.GetAsync(target.Id, token)).Value!;
        Assert.Equal(survivor?.Id, dependent.JumpHostProfileId);
        if (survivor == null)
            Assert.False((await first.SaveAsync(target, token)).Succeeded);
    }

    [Fact]
    public async Task JsonSshProfileRepositorySerializesConcurrentWritersAcrossInstances()
    {
        var directory = CreateDirectory();
        var firstRepository = new JsonSshProfileRepository(directory);
        var secondRepository = new JsonSshProfileRepository(directory);
        var first = CreateProfile(CredentialRef.New()) with { Name = "first" };
        var second = CreateProfile(CredentialRef.New()) with { Name = "second" };

        var results = await Task.WhenAll(
            firstRepository.SaveAsync(first, CancellationToken.None),
            secondRepository.SaveAsync(second, CancellationToken.None));
        var list = await firstRepository.ListAsync(CancellationToken.None);

        Assert.All(results, result => Assert.True(result.Succeeded));
        Assert.Contains(list.Value!, profile => profile.Id == first.Id);
        Assert.Contains(list.Value!, profile => profile.Id == second.Id);
    }

    [Fact]
    public async Task LocalCredentialStorePersistsAndResolvesPasswordWithoutPlaintext()
    {
        var directory = CreateDirectory();
        var store = new LocalCredentialStore(directory);
        var credentialRef = CredentialRef.New();
        var metadata = new CredentialMetadata(credentialRef, CredentialKind.Password, "prod");

        var save = await store.SaveAsync(
            metadata,
            new PasswordCredentialMaterial("dont-write-me"),
            CancellationToken.None);
        var resolve = await store.ResolveAsync(credentialRef, CancellationToken.None);
        var metadataJson = await File.ReadAllTextAsync(directory.CredentialMetadataFile);
        var secretJson = await File.ReadAllTextAsync(directory.CredentialSecretsFile);

        Assert.True(save.Succeeded);
        Assert.True(resolve.Succeeded);
        var material = Assert.IsType<PasswordCredentialMaterial>(resolve.Value!.Material);
        Assert.Equal("dont-write-me", material.Password);
        Assert.DoesNotContain("dont-write-me", metadataJson);
        Assert.DoesNotContain("dont-write-me", secretJson);
    }

    [Fact]
    public async Task LocalCredentialStorePersistsAndResolvesPrivateKeyWithoutPlaintext()
    {
        var directory = CreateDirectory();
        var store = new LocalCredentialStore(directory);
        var credentialRef = CredentialRef.New();
        var metadata = new CredentialMetadata(credentialRef, CredentialKind.PrivateKeyWithPassphrase, "prod-key");
        const string privateKeyBody = "VGhpcyBpcyBhIHByaXZhdGUga2V5IHRlc3QgZml4dHVyZQ==";
        const string privateKey = $"-----BEGIN PRIVATE KEY-----\n{privateKeyBody}\n-----END PRIVATE KEY-----";

        var save = await store.SaveAsync(
            metadata,
            new PrivateKeyCredentialMaterial(privateKey, "key-passphrase"),
            CancellationToken.None);
        var resolve = await store.ResolveAsync(credentialRef, CancellationToken.None);
        var metadataJson = await File.ReadAllTextAsync(directory.CredentialMetadataFile);
        var secretJson = await File.ReadAllTextAsync(directory.CredentialSecretsFile);

        Assert.True(save.Succeeded);
        Assert.True(resolve.Succeeded);
        var material = Assert.IsType<PrivateKeyCredentialMaterial>(resolve.Value!.Material);
        Assert.Equal(privateKey, material.PrivateKeyPem);
        Assert.Equal("key-passphrase", material.Passphrase);
        Assert.DoesNotContain(privateKeyBody, metadataJson);
        Assert.DoesNotContain("key-passphrase", metadataJson);
        Assert.DoesNotContain(privateKeyBody, secretJson);
        Assert.DoesNotContain("key-passphrase", secretJson);
    }

    [Fact]
    public async Task LocalCredentialStorePersistsAndResolvesKeyboardInteractiveWithoutPlaintext()
    {
        var directory = CreateDirectory();
        var store = new LocalCredentialStore(directory);
        var credentialRef = CredentialRef.New();
        var metadata = new CredentialMetadata(credentialRef, CredentialKind.KeyboardInteractive, "prod-kbi");
        var material = new KeyboardInteractiveCredentialMaterial(
            new Dictionary<string, string>
            {
                ["Password:"] = "dont-write-me"
            },
            "fallback-secret");

        var save = await store.SaveAsync(metadata, material, CancellationToken.None);
        var resolve = await store.ResolveAsync(credentialRef, CancellationToken.None);
        var secretJson = await File.ReadAllTextAsync(directory.CredentialSecretsFile);

        Assert.True(save.Succeeded);
        Assert.True(resolve.Succeeded);
        var resolved = Assert.IsType<KeyboardInteractiveCredentialMaterial>(resolve.Value!.Material);
        Assert.Equal("dont-write-me", resolved.Responses["Password:"]);
        Assert.Equal("fallback-secret", resolved.DefaultResponse);
        Assert.DoesNotContain("dont-write-me", secretJson);
        Assert.DoesNotContain("fallback-secret", secretJson);
    }

    [Fact]
    public async Task JsonNetworkInventoryStorePersistsSpacesAndNodes()
    {
        var directory = CreateDirectory();
        var store = new JsonNetworkInventoryStore(directory);
        var space = new NetworkSpace(Guid.NewGuid(), "prod-vpc");
        var node = new NetworkNode(
            NetworkNodeId.New(),
            space.Id,
            "app-1",
            new NetworkAddress("10.0.1.12", 22),
            SshProfileId.New(),
            NetworkNodeRole.Target);

        var saveSpace = await store.SaveSpaceAsync(space, CancellationToken.None);
        var saveNode = await store.SaveNodeAsync(node, CancellationToken.None);
        var spaces = await store.ListSpacesAsync(CancellationToken.None);
        var nodes = await store.ListNodesAsync(space.Id, CancellationToken.None);

        Assert.True(saveSpace.Succeeded);
        Assert.True(saveNode.Succeeded);
        Assert.Contains(space, spaces.Value!);
        Assert.Contains(node, nodes.Value!);
    }

    [Fact]
    public async Task JsonNetworkInventoryStoreDeletesNodesAndSpaces()
    {
        var directory = CreateDirectory();
        var store = new JsonNetworkInventoryStore(directory);
        var space = new NetworkSpace(Guid.NewGuid(), "prod-vpc");
        var node = new NetworkNode(
            NetworkNodeId.New(),
            space.Id,
            "app-1",
            new NetworkAddress("10.0.1.12", 22),
            SshProfileId.New(),
            NetworkNodeRole.Target);

        await store.SaveSpaceAsync(space, CancellationToken.None);
        await store.SaveNodeAsync(node, CancellationToken.None);

        var deleteNode = await store.DeleteNodeAsync(node.Id, CancellationToken.None);
        var nodesAfterNodeDelete = await store.ListNodesAsync(space.Id, CancellationToken.None);
        var deleteSpace = await store.DeleteSpaceAsync(space.Id, CancellationToken.None);
        var spacesAfterDelete = await store.ListSpacesAsync(CancellationToken.None);

        Assert.True(deleteNode.Succeeded);
        Assert.Empty(nodesAfterNodeDelete.Value!);
        Assert.True(deleteSpace.Succeeded);
        Assert.DoesNotContain(space, spacesAfterDelete.Value!);
        var lateSave = await new JsonNetworkInventoryStore(directory).SaveNodeAsync(node, CancellationToken.None);
        Assert.False(lateSave.Succeeded);
        Assert.Empty((await store.ListNodesAsync(space.Id, CancellationToken.None)).Value!);
    }

    [Fact]
    public async Task JsonCommandSnippetRepositoryDeletesSnippet()
    {
        var directory = CreateDirectory();
        var repository = new JsonCommandSnippetRepository(directory);
        var snippet = new CommandSnippet(CommandSnippetId.New(), "uptime", "uptime");

        await repository.SaveAsync(snippet, CancellationToken.None);
        var delete = await repository.DeleteAsync(snippet.Id, CancellationToken.None);
        var list = await repository.ListAsync(CancellationToken.None);

        Assert.True(delete.Succeeded);
        Assert.Empty(list.Value!);
    }

    [Fact]
    public async Task JsonPortForwardProfileRepositoryDeletesProfile()
    {
        var directory = CreateDirectory();
        var repository = new JsonPortForwardProfileRepository(directory);
        var profile = new PortForwardProfile(
            Guid.NewGuid(),
            "postgres",
            SshProfileId.New(),
            PortForwardKind.Local,
            new PortForwardEndpoint("127.0.0.1", 15432),
            new PortForwardEndpoint("127.0.0.1", 5432));

        await repository.SaveAsync(profile, CancellationToken.None);
        var delete = await repository.DeleteAsync(profile.Id, CancellationToken.None);
        var list = await repository.ListAsync(CancellationToken.None);

        Assert.True(delete.Succeeded);
        Assert.Empty(list.Value!);
    }

    [Fact]
    public async Task LocalImportExportServiceExportsConfigurationWithoutCredentialSecrets()
    {
        var directory = CreateDirectory();
        var profileRepository = new JsonSshProfileRepository(directory);
        var settingsRepository = new JsonApplicationSettingsRepository(directory);
        var inventoryStore = new JsonNetworkInventoryStore(directory);
        var snippetRepository = new JsonCommandSnippetRepository(directory);
        var portForwardRepository = new JsonPortForwardProfileRepository(directory);
        var credentialStore = new LocalCredentialStore(directory);
        var service = new LocalImportExportService(
            profileRepository,
            settingsRepository,
            inventoryStore,
            snippetRepository,
            portForwardRepository);
        var credentialRef = CredentialRef.New();
        var profile = CreateProfile(credentialRef);
        var space = new NetworkSpace(Guid.NewGuid(), "prod");
        var node = new NetworkNode(
            NetworkNodeId.New(),
            space.Id,
            "app",
            new NetworkAddress("10.0.0.10"),
            profile.Id,
            NetworkNodeRole.Target);
        var snippet = new CommandSnippet(CommandSnippetId.New(), "uptime", "uptime");
        var forward = new PortForwardProfile(
            Guid.NewGuid(),
            "postgres",
            profile.Id,
            PortForwardKind.Local,
            new PortForwardEndpoint("127.0.0.1", 15432),
            new PortForwardEndpoint("127.0.0.1", 5432));

        await profileRepository.SaveAsync(profile, CancellationToken.None);
        await settingsRepository.SaveAsync(new ApplicationSettings("Dark", "utf-8", directory.LogsDirectory), CancellationToken.None);
        await inventoryStore.SaveSpaceAsync(space, CancellationToken.None);
        await inventoryStore.SaveNodeAsync(node, CancellationToken.None);
        await snippetRepository.SaveAsync(snippet, CancellationToken.None);
        await portForwardRepository.SaveAsync(forward, CancellationToken.None);
        await credentialStore.SaveAsync(
            new CredentialMetadata(credentialRef, CredentialKind.Password, "prod"),
            new PasswordCredentialMaterial("dont-export-me"),
            CancellationToken.None);

        var export = await service.ExportAsync(CancellationToken.None);
        var packageText = string.Join(Environment.NewLine, export.Value!.Sections.Values);

        Assert.True(export.Succeeded);
        Assert.Contains("profiles", export.Value.Sections.Keys);
        Assert.Contains("network-inventory", export.Value.Sections.Keys);
        Assert.Contains("command-snippets", export.Value.Sections.Keys);
        Assert.Contains("port-forward-profiles", export.Value.Sections.Keys);
        Assert.Contains(profile.Id.Value.ToString(), packageText);
        Assert.DoesNotContain("dont-export-me", packageText);
    }

    [Fact]
    public async Task LocalImportExportServicePreviewReportsExistingProfileConflict()
    {
        var directory = CreateDirectory();
        var profileRepository = new JsonSshProfileRepository(directory);
        var service = new LocalImportExportService(
            profileRepository,
            new JsonApplicationSettingsRepository(directory),
            new JsonNetworkInventoryStore(directory),
            new JsonCommandSnippetRepository(directory),
            new JsonPortForwardProfileRepository(directory));
        var profile = CreateProfile(CredentialRef.New());

        await profileRepository.SaveAsync(profile, CancellationToken.None);
        var package = await service.ExportAsync(CancellationToken.None);
        var preview = await service.PreviewImportAsync(package.Value!, CancellationToken.None);

        Assert.True(preview.Succeeded);
        Assert.Contains(preview.Value!, conflict =>
            conflict.Section == "profiles"
            && conflict.Key == profile.Id.Value.ToString()
            && conflict.Kind == ImportConflictKind.AlreadyExists);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private AtomSshDataDirectory CreateDirectory()
    {
        var directory = new AtomSshDataDirectory(_tempDirectory);
        var result = directory.EnsureCreated();
        Assert.True(result.Succeeded);
        return directory;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HostDeletionPreservesLegacyBindingsOnFailureAndCommitsOnlyItsOwnBinding(bool enveloped)
    {
        var directory = CreateDirectory();
        var token = CancellationToken.None;
        var a = CreateProfile(CredentialRef.New());
        var b = a with { Id = SshProfileId.New(), Name = "Other host" };
        var proxy = new ProxyProfile(Guid.NewGuid(), "Old proxy", ProxyProtocol.Socks5, "localhost", 1080);
        var orphan = SshProfileId.New();
        var oldCatalog = new ProxyCatalog
        {
            Proxies = [proxy],
            HostBindings = new() { [a.Id.Value] = proxy.Id, [b.Id.Value] = proxy.Id, [orphan.Value] = proxy.Id }
        };
        static string Legacy<T>(T value, bool wrapped) => wrapped
            ? JsonSerializer.Serialize(new { schemaVersion = 1, data = value }) : JsonSerializer.Serialize(value);
        var originalHosts = Legacy(new[] { a, b }, enveloped);
        var originalProxies = Legacy(oldCatalog, !enveloped);
        var proxyPath = Path.Combine(directory.RootPath, "proxies.json");
        await File.WriteAllTextAsync(directory.ProfilesFile, originalHosts, token);
        await File.WriteAllTextAsync(proxyPath, originalProxies, token);
        var temp = directory.ProfilesFile + ".tmp";
        var profiles = new JsonSshProfileRepository(directory);
        var proxies = new JsonProxyRepository(directory);

        Directory.CreateDirectory(temp);
        Assert.False((await profiles.DeleteAsync(a.Id, token)).Succeeded);
        Assert.Equal(originalHosts, await File.ReadAllTextAsync(directory.ProfilesFile, token));
        Assert.Equal(originalProxies, await File.ReadAllTextAsync(proxyPath, token));
        Assert.Equal(a, (await new JsonSshProfileRepository(directory).GetAsync(a.Id, token)).Value);
        Assert.Equal(proxy.Id, (await new JsonProxyRepository(directory).ReadAsync(token)).Value!.HostBindings[a.Id.Value]);
        Directory.Delete(temp);

        // A killed writer may leave an uncommitted temporary document.
        await File.WriteAllTextAsync(temp, "{", token);
        Assert.True((await profiles.DeleteAsync(a.Id, token)).Succeeded);
        Assert.False((await proxies.BindAsync(a.Id, proxy.Id, token)).Succeeded);
        var reopened = new JsonSshProfileRepository(directory);
        Assert.Equal(b, Assert.Single((await reopened.ListAsync(token)).Value!));
        var catalog = (await new JsonProxyRepository(directory).ReadAsync(token)).Value!;
        Assert.Equal(proxy, Assert.Single(catalog.Proxies));
        Assert.Equal(KeyValuePair.Create(b.Id.Value, proxy.Id), Assert.Single(catalog.HostBindings));
        Assert.Equal(originalProxies, await File.ReadAllTextAsync(proxyPath, token));
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(directory.ProfilesFile, token));
        Assert.Equal(3, doc.RootElement.GetProperty("SchemaVersion").GetInt32());
        await File.WriteAllTextAsync(proxyPath, "{", token);
        Assert.True((await reopened.SaveAsync(a, token)).Succeeded);
        Assert.False((await new JsonProxyRepository(directory).ReadAsync(token)).Value!.HostBindings.ContainsKey(a.Id.Value));
    }

    [Theory]
    [InlineData("[]", "{")]
    [InlineData("{\"SchemaVersion\":2,\"Data\":{\"Profiles\":[],\"ProxyCatalog\":{}}}", "{}")]
    [InlineData("{\"SchemaVersion\":3,\"Data\":[]}", "{}")]
    [InlineData("{\"SchemaVersion\":4,\"Data\":{}}", "{}")]
    public async Task InvalidOrNewerCatalogCannotBeOverwritten(string hostData, string proxyData)
    {
        var directory = CreateDirectory();
        var token = CancellationToken.None;
        await File.WriteAllTextAsync(directory.ProfilesFile, hostData, token);
        await File.WriteAllTextAsync(Path.Combine(directory.RootPath, "proxies.json"), proxyData, token);
        var profiles = new JsonSshProfileRepository(directory);
        Assert.False((await profiles.ListAsync(token)).Succeeded);
        Assert.False((await profiles.SaveAsync(CreateProfile(CredentialRef.New()), token)).Succeeded);
        Assert.False((await new JsonProxyRepository(directory).ReadAsync(token)).Succeeded);
        Assert.Equal(hostData, await File.ReadAllTextAsync(directory.ProfilesFile, token));
    }

    [Fact]
    public async Task RenamingLegacyGroupCommitsItsMembersTogetherAndKeepsEmptyGroups()
    {
        var directory = CreateDirectory();
        var production = new SshProfileGroup("Production");
        var empty = new SshProfileGroup("Staging", Guid.NewGuid());
        var first = CreateProfile(CredentialRef.New()) with { Group = production };
        var second = first with { Id = SshProfileId.New(), Name = "Second host" };
        var oldHosts = JsonSerializer.Serialize(new { SchemaVersion = 2, Data = new { Profiles = new[] { first, second }, ProxyCatalog = new ProxyCatalog() } });
        await File.WriteAllTextAsync(directory.ProfilesFile, oldHosts);
        await File.WriteAllTextAsync(Path.Combine(directory.RootPath, "groups.json"), JsonSerializer.Serialize(new[] { empty }));

        var groups = new JsonProfileGroups(directory);
        var original = (await groups.ListAsync(default)).Value!.Single(g => g.Name == production.Name);
        Assert.NotNull(original.Id);
        Assert.False((await groups.RenameAsync(original, "staging", default)).Succeeded);
        Assert.False((await groups.RemoveAsync(original, default)).Succeeded);
        var temp = Directory.CreateDirectory(directory.ProfilesFile + ".tmp");
        Assert.False((await groups.RenameAsync(original, "Live", default)).Succeeded);
        Assert.Equal(oldHosts, await File.ReadAllTextAsync(directory.ProfilesFile));
        temp.Delete();

        Assert.True((await groups.RenameAsync(original, "Live", default)).Succeeded);
        var renamed = original with { Name = "Live" };
        var profiles = new JsonSshProfileRepository(directory);
        Assert.True((await profiles.SaveAsync(first with { Group = original }, default)).Succeeded);
        var members = (await profiles.ListAsync(default)).Value!;
        Assert.Equal(2, members.Count);
        Assert.All(members, host => Assert.Equal(renamed, host.Group));
        Assert.False((await groups.RenameAsync(original, "Stale name", default)).Succeeded);
        Assert.True((await groups.RemoveAsync(empty, default)).Succeeded);
        Assert.Equal(renamed, Assert.Single((await new JsonProfileGroups(directory).ListAsync(default)).Value!));

        var imported = first with { Id = SshProfileId.New(), Group = production };
        Assert.True((await profiles.SaveAsync(imported, default)).Succeeded);
        var reusedName = (await groups.ListAsync(default)).Value!.Single(g => g.Name == production.Name);
        Assert.NotEqual(renamed.Id, reusedName.Id);
    }

    [Fact]
    public async Task DeletedHostCannotRetainAConcurrentProxyBinding()
    {
        var directory = CreateDirectory();
        var token = CancellationToken.None;
        var profiles = new JsonSshProfileRepository(directory);
        var proxies = new JsonProxyRepository(directory);
        var host = CreateProfile(CredentialRef.New());
        var proxy = new ProxyProfile(Guid.NewGuid(), "Proxy", ProxyProtocol.HttpConnect, "localhost", 8080);
        Assert.True((await proxies.SaveAsync(proxy, token)).Succeeded);
        for (var i = 0; i < 8; i++)
        {
            Assert.True((await profiles.SaveAsync(host, token)).Succeeded);
            var changes = i % 2 == 0
                ? new[] { proxies.BindAsync(host.Id, proxy.Id, token), profiles.DeleteAsync(host.Id, token) }
                : new[] { profiles.DeleteAsync(host.Id, token), proxies.BindAsync(host.Id, proxy.Id, token) };
            await Task.WhenAll(changes);
            Assert.True((await changes[i % 2 == 0 ? 1 : 0]).Succeeded);
            Assert.Null((await profiles.GetAsync(host.Id, token)).Value);
            Assert.Empty((await proxies.ReadAsync(token)).Value!.HostBindings);
        }
    }

    [Fact]
    public async Task ProxyDeletionChecksTheReviewedHostsAndReplacesReferencesAtomically()
    {
        var directory = CreateDirectory();
        var store = new JsonProxyRepository(directory);
        var profiles = new JsonSshProfileRepository(directory);
        var first = new ProxyProfile(Guid.NewGuid(), "Old", ProxyProtocol.Socks5, "127.0.0.1", 1080);
        var other = new ProxyProfile(Guid.NewGuid(), "New", ProxyProtocol.HttpConnect, "127.0.0.1", 8080);
        var token = CancellationToken.None;
        var hosts = new[] { CreateProfile(CredentialRef.New()), CreateProfile(CredentialRef.New()) };
        Assert.True((await profiles.SaveManyAsync(hosts, token)).Succeeded);
        var a = hosts[0].Id;
        var b = hosts[1].Id;
        Assert.True((await store.SaveAsync(first, token)).Succeeded); Assert.True((await store.SaveAsync(other, token)).Succeeded);
        Assert.True((await store.BindAsync(a, first.Id, token)).Succeeded);
        Assert.True((await store.BindAsync(b, first.Id, token)).Succeeded);
        Assert.False((await store.DeleteAsync(first.Id, other.Id, [a.Value], token)).Succeeded);
        var before = (await store.ReadAsync(token)).Value!;
        Assert.Equal(2, before.Proxies.Count); Assert.All(before.HostBindings.Values, id => Assert.Equal(first.Id, id));
        Assert.True((await store.DeleteAsync(first.Id, other.Id, [a.Value, b.Value], token)).Succeeded);
        var after = (await store.ReadAsync(token)).Value!; Assert.Single(after.Proxies);
        Assert.All(after.HostBindings.Values, id => Assert.Equal(other.Id, id));
    }

    [Fact]
    public void OpenSshPreviewHonorsAliasesDefaultsCommentsAndNonDefaultPorts()
    {
        var parser = new AtomSSH.Infrastructure.ImportExport.OpenSshReader();
        var config = parser.Parse("Host first second # comment\n HostName server.example\n Port 2222\nHost *\n User alice", false, []);
        Assert.Equal(new[] { "first", "second" }, config.Hosts.Select(h => h.Alias));
        Assert.All(config.Hosts, h => Assert.Equal(("server.example", 2222, "alice"), (h.Address, h.Port, h.User)));
        var name = System.Text.Encoding.ASCII.GetBytes("ssh-ed25519");
        var bytes = new byte[4 + name.Length + 36]; bytes[3] = (byte)name.Length; name.CopyTo(bytes, 4); bytes[4 + name.Length + 3] = 32;
        var key = parser.Parse("[server.example]:2222 ssh-ed25519 " + Convert.ToBase64String(bytes), true, []).Keys.Single();
        Assert.Equal(2222, key.Endpoint.Port);
        Assert.Equal(Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(bytes)).TrimEnd('='), key.Fingerprint.Value);
    }

    private static SshProfile CreateProfile(CredentialRef credentialRef)
    {
        return new SshProfile(
            SshProfileId.New(),
            "prod",
            new SshEndpoint(new HostName("prod.internal"), 22),
            "ops",
            SshAuthMethod.Password,
            credentialRef,
            Group: null,
            TerminalProfile: null);
    }
}
