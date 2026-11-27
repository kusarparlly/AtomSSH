using System.Text.Json;
using AtomSSH.Application.DependencyInjection;
using AtomSSH.Application.ImportExport;
using AtomSSH.Application.Monitoring;
using AtomSSH.Application.Network;
using AtomSSH.Application.PortForwarding;
using AtomSSH.Application.Profiles;
using AtomSSH.Application.Sessions;
using AtomSSH.Application.Sftp;
using AtomSSH.Application.Transfers;
using AtomSSH.Core.CommandSnippets;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.ImportExport;
using AtomSSH.Core.Monitoring;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.DependencyInjection;
using AtomSSH.Infrastructure.Transfers;
using AtomSSH.Network.DependencyInjection;
using AtomSSH.Session.DependencyInjection;
using AtomSSH.Transfer.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Desktop.Tests;

public sealed class ReleaseWorkflowTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("AtomSSH.ReleaseWorkflow-");
    private static readonly CancellationToken Token = CancellationToken.None;

    private ServiceProvider Build(bool fakeSessions = false)
    {
        var services = new ServiceCollection().AddSingleton(new AtomSshDataDirectory(_directory.FullName))
            .AddAtomSSHInfrastructure().AddAtomSSHNetwork().AddAtomSSHSession().AddAtomSSHTransfer().AddAtomSSHApplication();
        if (fakeSessions) services.AddAtomSSHFakeSession();
        return services.BuildServiceProvider();
    }

    public void Dispose() => _directory.Delete(true);

    [Theory]
    [InlineData("hold-browser")]
    [InlineData("unresponsive")]
    public async Task OnlyAnExitedPeerCanBeIgnoredDuringDeletion(string command)
    {
        await using var services = Build();
        var profiles = services.GetRequiredService<ISshProfileRepository>();
        var host = new SshProfile(SshProfileId.New(), "Saved", new(new("saved.invalid"), 22), "ops",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        Assert.True((await profiles.SaveAsync(host, Token)).Succeeded);
        var deletion = services.GetRequiredService<ProfileAppService>();
        using var child = ProfilePeerWorker.Start(command, _directory, host.Id);
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var ready = await child.StandardOutput.ReadLineAsync(deadline.Token);
            Assert.NotNull(ready);
            var blocked = await deletion.DeleteAsync(host.Id, deadline.Token);
            Assert.False(blocked.Succeeded);
            if (command == "hold-browser")
            {
                var browser = new ProfileReference(ProfileReferenceKind.SftpBrowser, Guid.Parse(ready));
                Assert.Equal(browser, Assert.Single(blocked.Error!.DeletionReview!.References));
                var batch = Enumerable.Range(0, 255).Select(_ => SshProfileId.New()).Append(host.Id).ToArray();
                var previews = await Task.WhenAll(deletion.ReviewDeletionAsync(batch, deadline.Token),
                    deletion.ReviewDeletionAsync([host.Id], deadline.Token));
                Assert.All(previews, preview =>
                {
                    Assert.True(preview.Succeeded, preview.Error?.Summary);
                    Assert.Equal(browser, Assert.Single(Assert.Single(preview.Value!, row => row.Id == host.Id).References));
                });
            }
            else
                Assert.True(blocked.Error is { IsRetryable: true, Kind: SshErrorKind.Configuration });
            Assert.Equal(host, (await profiles.GetAsync(host.Id, Token)).Value);
        }
        finally { await ProfilePeerWorker.StopAsync(child); }
        Assert.True((await deletion.DeleteAsync(host.Id, Token)).Succeeded);
        Assert.Empty(Directory.GetFiles(Path.Combine(_directory.FullName, "profile-instances"), "*.peer"));
    }

    [Fact]
    public async Task SavingAnotherPanelCannotRestoreADeletedHostReferenceOrLoseAnUnseenPanel()
    {
        await using var first = Build();
        await using var second = Build();
        var owner = first.GetRequiredService<MonitorAppService>();
        var editor = second.GetRequiredService<MonitorAppService>();
        var host = new SshProfile(SshProfileId.New(), "Saved", new(new("saved.invalid"), 22), "ops",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        Assert.True((await first.GetRequiredService<ISshProfileRepository>().SaveAsync(host, Token)).Succeeded);
        var old = new MonitorPanel(Guid.NewGuid(), "Removed", true, 80, new() { [host.Id.Value] = null });
        Assert.True((await owner.SaveAsync(old, false, Token)).Succeeded);
        Assert.True((await editor.LoadAsync(Token)).Succeeded);
        Assert.True((await owner.SaveAsync(old, true, Token)).Succeeded);
        Assert.True((await first.GetRequiredService<ProfileAppService>().DeleteAsync(host.Id, Token)).Succeeded);
        var other = new MonitorPanel(Guid.NewGuid(), "New in first instance", true, 70, new());
        var mine = new MonitorPanel(Guid.NewGuid(), "New in second instance", true, 60, new());
        Assert.True((await owner.SaveAsync(other, false, Token)).Succeeded);
        Assert.True((await editor.SaveAsync(mine, false, Token)).Succeeded);
        Assert.Equal(new[] { other.Id, mine.Id }, editor.Snapshot().Panels.Select(panel => panel.Id));
        var saved = await first.GetRequiredService<IMonitorPanelStore>().ReadAsync(Token);
        Assert.Equal(new[] { other.Id, mine.Id }, saved.Value!.Select(panel => panel.Id));
    }

    [Fact]
    public async Task HostDeletionReviewsEveryReferenceAndOnlyCommitsConfirmedHostsAfterRestart()
    {
        var a = new SshProfile(SshProfileId.New(), "Jump", new(new("jump.invalid"), 22), "ops",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        var b = a with { Id = SshProfileId.New(), Name = "Target", JumpHostProfileId = a.Id };
        var c = a with { Id = SshProfileId.New(), Name = "Can remove" };
        var d = a with { Id = SshProfileId.New(), Name = "Starts uploading" };
        var rule = new PortForwardProfile(Guid.NewGuid(), "Database", a.Id, PortForwardKind.Local,
            new("localhost", 25432), new("localhost", 5432));
        await using (var first = Build())
        {
            var repo = first.GetRequiredService<ISshProfileRepository>();
            foreach (var profile in new[] { a, b, c, d }) Assert.True((await repo.SaveAsync(profile, Token)).Succeeded);
            Assert.True((await first.GetRequiredService<IPortForwardProfileRepository>().SaveAsync(rule, Token)).Succeeded);
        }
        await using var services = Build();
        var app = services.GetRequiredService<ProfileAppService>();
        var profiles = services.GetRequiredService<ISshProfileRepository>();
        var preview = (await app.ReviewDeletionAsync([d.Id, a.Id, c.Id, d.Id], Token)).Value!;
        var blocked = Assert.Single(preview, row => row.Id == a.Id);
        Assert.False(blocked.CanDelete);
        Assert.Equal(2, blocked.References.Count);
        Assert.Contains(new ProfileReference(ProfileReferenceKind.JumpHost, b.Id.Value, b.Name), blocked.References);
        Assert.Contains(new ProfileReference(ProfileReferenceKind.ForwardRule, rule.Id, rule.Name), blocked.References);
        var confirmed = preview.Where(row => row.CanDelete).Select(row => row.Id).ToArray();
        Assert.Equal(new[] { d.Id, c.Id }, confirmed);
        Assert.Equal(4, (await profiles.ListAsync(Token)).Value!.Count);

        Assert.True((await profiles.SaveAsync(b with { JumpHostProfileId = null }, Token)).Succeeded);
        Assert.True((await services.GetRequiredService<IPortForwardProfileRepository>().DeleteAsync(rule.Id, Token)).Succeeded);
        var upload = new SftpTransferTask(TransferTaskId.New(), d.Id, TransferDirection.Upload,
            new(Path.Combine(_directory.FullName, "file")), new("/file"), TransferOverwritePolicy.FailIfExists,
            DateTimeOffset.UtcNow, TransferStatus.Pending);
        Assert.True((await services.GetRequiredService<ITransferTaskStore>().SaveAsync(upload, Token)).Succeeded);
        var commit = await app.DeleteConfirmedAsync(confirmed, Token);
        Assert.True(commit[c.Id].Succeeded);
        var late = Assert.Single(commit[d.Id].Error!.DeletionReview!.References);
        Assert.Equal(new ProfileReference(ProfileReferenceKind.Upload, upload.Id.Value, "/file"), late);
        Assert.False(commit.ContainsKey(a.Id));
        Assert.Null((await profiles.GetAsync(c.Id, Token)).Value);
        Assert.NotNull((await profiles.GetAsync(a.Id, Token)).Value);
        Assert.NotNull((await profiles.GetAsync(d.Id, Token)).Value);
        Assert.True((await services.GetRequiredService<ITransferStateStore>()
            .SaveAsync(new(upload.Id, 0, null, null, TransferStatus.Cancelled), Token)).Succeeded);
        Assert.True((await app.DeleteAsync(d.Id, Token)).Succeeded);
        Assert.Contains((await services.GetRequiredService<ITransferTaskStore>().ListSftpAsync(Token)).Value!, row => row.Id == upload.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransferInRoutePlanningProtectsItsHostsUntilCancellation(bool relay)
    {
        await using var services = Build();
        var profiles = services.GetRequiredService<ISshProfileRepository>();
        var host = new SshProfile(SshProfileId.New(), "Source", new(new("source.invalid"), 22), "ops",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        var target = host with { Id = SshProfileId.New(), Name = "Target" };
        Assert.True((await profiles.SaveManyAsync([host, target], Token)).Succeeded);
        var planner = new PausedPlanner(services.GetRequiredService<IConnectionRoutePlanner>());
        var app = ActivatorUtilities.CreateInstance<TransferAppService>(services, planner);
        var deletion = services.GetRequiredService<ProfileAppService>();
        var tasks = services.GetRequiredService<ITransferTaskStore>();
        using var cancel = new CancellationTokenSource();
        var id = TransferTaskId.New();
        var create = relay
            ? app.CreateRemoteCopyAsync(new(id, host.Id, target.Id, new("/from"), new("/to"), RemoteCopyMode.LocalRelay,
                TransferOverwritePolicy.FailIfExists, DateTimeOffset.UtcNow, TransferStatus.Pending), cancel.Token)
            : app.CreateSftpTransferAsync(new(id, host.Id, TransferDirection.Upload, new("from"), new("/to"),
                TransferOverwritePolicy.FailIfExists, DateTimeOffset.UtcNow, TransferStatus.Pending), cancel.Token);
        try
        {
            await planner.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty((await tasks.ListSftpAsync(Token)).Value!);
            Assert.Empty((await tasks.ListRemoteCopyAsync(Token)).Value!);
            var sourceRef = Assert.Single((await deletion.DeleteAsync(host.Id, Token)).Error!.DeletionReview!.References);
            Assert.Equal(new ProfileReference(relay ? ProfileReferenceKind.CopySource : ProfileReferenceKind.Upload,
                id.Value, relay ? "/from" : "/to"), sourceRef);
            var foreign = await ProfilePeerWorker.RunAsync("delete", _directory, host.Id);
            Assert.Equal(sourceRef with { Name = null }, Assert.Single(foreign.References));
            if (relay)
            {
                Assert.Equal(new ProfileReference(ProfileReferenceKind.CopyTarget, id.Value, "/to"),
                    Assert.Single((await deletion.DeleteAsync(target.Id, Token)).Error!.DeletionReview!.References));
                Assert.Equal(new ProfileReference(ProfileReferenceKind.CopyTarget, id.Value),
                    Assert.Single((await ProfilePeerWorker.RunAsync("delete", _directory, target.Id)).References));
            }
        }
        finally
        {
            cancel.Cancel();
            planner.Continue.TrySetResult();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await create);
        Assert.True((await deletion.DeleteAsync(host.Id, Token)).Succeeded);
        Assert.True((await deletion.DeleteAsync(target.Id, Token)).Succeeded);
    }

    [Fact]
    public async Task NewConnectionsTransfersAndConfigurationCannotEnterDuringHostDeletion()
    {
        await using var services = Build();
        var profiles = services.GetRequiredService<ISshProfileRepository>();
        var blockedRead = new PausedProfileList(profiles);
        var deletion = ActivatorUtilities.CreateInstance<ProfileAppService>(services, blockedRead);
        var host = new SshProfile(SshProfileId.New(), "Host", new(new("host.invalid"), 22), "ops",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        Assert.True((await profiles.SaveAsync(host, Token)).Succeeded);
        var deleting = deletion.DeleteAsync(host.Id, Token);
        var transfer = services.GetRequiredService<TransferAppService>();
        var download = new SftpTransferTask(TransferTaskId.New(), host.Id, TransferDirection.Download, new("to"),
            new("/from"), TransferOverwritePolicy.FailIfExists, DateTimeOffset.UtcNow, TransferStatus.Pending);
        try
        {
            await blockedRead.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var foreign = await ProfilePeerWorker.RunAsync("save-panel", _directory, host.Id);
            Assert.True(!foreign.Succeeded && foreign.Retryable);
            var rejected = await transfer.CreateSftpTransferAsync(download, Token).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(rejected.Succeeded);
            Assert.True(rejected.Error!.IsRetryable);
            Assert.Empty((await services.GetRequiredService<ITransferTaskStore>().ListSftpAsync(Token)).Value!);
            var rule = ForwardRule(host.Id);
            var forwards = services.GetRequiredService<PortForwardAppService>();
            Assert.True((await services.GetRequiredService<SessionAppService>().OpenTerminalAsync(host, Token)).Error!.IsRetryable);
            Assert.True((await services.GetRequiredService<SftpAppService>().OpenAsync(host.Id, null, Token)).Error!.IsRetryable);
            Assert.True((await forwards.StartAsync(rule, Token)).Error!.IsRetryable);
            Assert.True((await forwards.SaveAsync(rule, Token)).Error!.IsRetryable);
            var node = new NetworkNode(NetworkNodeId.New(), Guid.NewGuid(), "Node", new("host.invalid"), host.Id, NetworkNodeRole.Target);
            Assert.True((await services.GetRequiredService<NetworkInventoryAppService>().SaveNodeAsync(node, Token)).Error!.IsRetryable);
            var panel = new MonitorPanel(Guid.NewGuid(), "Panel", true, 75, new() { [host.Id.Value] = null });
            Assert.True((await services.GetRequiredService<MonitorAppService>().SaveAsync(panel, false, Token)).Error!.IsRetryable);
        }
        finally { blockedRead.Continue.SetResult(); }
        Assert.True((await deleting).Succeeded);
        Assert.False((await transfer.CreateSftpTransferAsync(download, Token)).Succeeded);
        Assert.Null((await profiles.GetAsync(host.Id, Token)).Value);
        Assert.False((await services.GetRequiredService<SessionAppService>().OpenTerminalAsync(host, Token)).Succeeded);
    }

    private static PortForwardProfile ForwardRule(SshProfileId host) => new(Guid.NewGuid(), "Forward", host,
        PortForwardKind.Local, new("localhost", 12543), new("localhost", 5432));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpeningResourcesKeepTheirIdentityUntilCloseOrCancellation(bool cancel)
    {
        await using var services = Build(fakeSessions: true);
        var host = new SshProfile(SshProfileId.New(), "Test", new(new("host.invalid"), 22), "ops",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        Assert.True((await services.GetRequiredService<ISshProfileRepository>().SaveAsync(host, Token)).Succeeded);
        var deletion = services.GetRequiredService<ProfileAppService>();
        var realPlanner = services.GetRequiredService<IConnectionRoutePlanner>();
        var terminalGate = new PausedPlanner(realPlanner);
        var sftpGate = new PausedPlanner(realPlanner);
        var forwardGate = new PausedPlanner(realPlanner);
        var sessions = ActivatorUtilities.CreateInstance<SessionAppService>(services, terminalGate);
        var sftp = ActivatorUtilities.CreateInstance<SftpAppService>(services, sftpGate);
        var forwards = ActivatorUtilities.CreateInstance<PortForwardAppService>(services, forwardGate);
        using var stop = new CancellationTokenSource();
        var terminal = sessions.OpenTerminalAsync(host.Id, stop.Token);
        var browser = sftp.OpenAsync(host.Id, null, stop.Token);
        var forward = forwards.StartAsync(ForwardRule(host.Id), stop.Token);
        Dictionary<ProfileReferenceKind, Guid> ids;
        try
        {
            await Task.WhenAll(terminalGate.Ready.Task, sftpGate.Ready.Task, forwardGate.Ready.Task).WaitAsync(TimeSpan.FromSeconds(5));
            var review = (await deletion.DeleteAsync(host.Id, Token)).Error!.DeletionReview!;
            ids = review.References.ToDictionary(reference => reference.Kind, reference => reference.Id);
            Assert.Equal(3, ids.Count);
        }
        finally
        {
            if (cancel) stop.Cancel();
            terminalGate.Continue.SetResult();
            sftpGate.Continue.SetResult();
            forwardGate.Continue.SetResult();
        }
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await terminal);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await browser);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await forward);
        }
        else
        {
            var session = (await terminal).Value;
            using var directory = (await browser).Value!;
            var instance = (await forward).Value;
            Assert.Equal(ids[ProfileReferenceKind.SshSession], session.Value);
            Assert.Equal(ids[ProfileReferenceKind.ForwardInstance], instance.Value);
            Assert.Equal(ids[ProfileReferenceKind.SftpBrowser], Assert.Single(services.GetRequiredService<ISftpBrowser>().GetActiveBrowserIds(host.Id)));
            var active = (await deletion.DeleteAsync(host.Id, Token)).Error!.DeletionReview!.References;
            Assert.Equal(3, active.Count);
            Assert.All(active, row => Assert.Equal(ids[row.Kind], row.Id));
            Assert.True((await sessions.CloseAsync(session, Token)).Succeeded);
            Assert.True((await forwards.StopAsync(instance, Token)).Succeeded);
        }
        Assert.True((await deletion.DeleteAsync(host.Id, Token)).Succeeded);
    }

    [Theory]
    [InlineData(ProfileReferenceKind.ForwardRule)]
    [InlineData(ProfileReferenceKind.MonitorPanel)]
    [InlineData(ProfileReferenceKind.NetworkNode)]
    public async Task ConfigurationReferencesProtectHostsBeforeAndAfterPublication(ProfileReferenceKind kind)
    {
        await using var services = Build();
        var profiles = services.GetRequiredService<ISshProfileRepository>();
        var deletion = services.GetRequiredService<ProfileAppService>();
        var host = new SshProfile(SshProfileId.New(), "Test", new(new("host.invalid"), 22), "ops",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        Assert.True((await profiles.SaveAsync(host, Token)).Succeeded);
        var paused = new PausedProfileList(profiles, pauseGet: true);
        var rule = ForwardRule(host.Id);
        var panel = new MonitorPanel(Guid.NewGuid(), "Panel", true, 80, new() { [host.Id.Value] = null });
        var node = new NetworkNode(NetworkNodeId.New(), Guid.NewGuid(), "Node", new("host.invalid"), host.Id, NetworkNodeRole.Target);
        var inventory = ActivatorUtilities.CreateInstance<NetworkInventoryAppService>(services, paused);
        Assert.True((await inventory.SaveSpaceAsync(new(node.NetworkSpaceId, "Space"), Token)).Succeeded);
        var forwards = ActivatorUtilities.CreateInstance<PortForwardAppService>(services, paused);
        await using var monitor = ActivatorUtilities.CreateInstance<MonitorAppService>(services, paused);
        var (expected, save) = kind switch
        {
            ProfileReferenceKind.ForwardRule => (new ProfileReference(kind, rule.Id, rule.Name), forwards.SaveAsync(rule, Token)),
            ProfileReferenceKind.MonitorPanel => (new ProfileReference(kind, panel.Id, panel.Name), monitor.SaveAsync(panel, false, Token)),
            ProfileReferenceKind.NetworkNode => (new ProfileReference(kind, node.Id.Value, node.Name), inventory.SaveNodeAsync(node, Token)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        try
        {
            await paused.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(expected, Assert.Single((await deletion.DeleteAsync(host.Id, Token)).Error!.DeletionReview!.References));
            Assert.Equal(expected with { Name = null },
                Assert.Single((await ProfilePeerWorker.RunAsync("delete", _directory, host.Id)).References));
        }
        finally { paused.Continue.SetResult(); }
        Assert.True((await save).Succeeded);
        Assert.Equal(expected, Assert.Single((await deletion.DeleteAsync(host.Id, Token)).Error!.DeletionReview!.References));
        Assert.Equal(expected, Assert.Single((await ProfilePeerWorker.RunAsync("delete", _directory, host.Id)).References));
        var removed = kind switch
        {
            ProfileReferenceKind.ForwardRule => await forwards.DeleteAsync(rule.Id, Token),
            ProfileReferenceKind.MonitorPanel => await monitor.SaveAsync(panel, true, Token),
            _ => await inventory.DeleteNodeAsync(node.Id, Token)
        };
        Assert.True(removed.Succeeded);
        Assert.True((await deletion.DeleteAsync(host.Id, Token)).Succeeded);
        Assert.False((await forwards.SaveAsync(rule, Token)).Succeeded);
        Assert.False((await inventory.SaveNodeAsync(node, Token)).Succeeded);
        Assert.False((await monitor.SaveAsync(panel, false, Token)).Succeeded);
    }

    private sealed class PausedPlanner(IConnectionRoutePlanner inner) : IConnectionRoutePlanner
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<OperationResult<ConnectionRoute>> PlanAsync(ConnectionRoutePlanningRequest request, CancellationToken token)
        {
            Ready.TrySetResult();
            await Continue.Task.WaitAsync(token);
            return await inner.PlanAsync(request, token);
        }
    }

    [Fact]
    public async Task ReviewedAndBulkImportsMustKeepTheirReferencedHostUntilTheWriteCompletes()
    {
        await using var services = Build();
        var profiles = services.GetRequiredService<ISshProfileRepository>();
        var deletion = services.GetRequiredService<ProfileAppService>();
        var host = new SshProfile(SshProfileId.New(), "Test", new(new("host.invalid"), 22), "ops",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        var rule = ForwardRule(host.Id);
        var package = new ImportExportPackage("1", DateTimeOffset.UtcNow, new Dictionary<string, string>
            { ["port-forward-profiles"] = JsonSerializer.Serialize(new[] { rule }) });
        Assert.True((await profiles.SaveAsync(host, Token)).Succeeded);
        var paused = new PausedProfileList(profiles);
        var importer = ActivatorUtilities.CreateInstance<ImportExportAppService>(services, paused);
        var reviewer = ActivatorUtilities.CreateInstance<PackageReview>(services, importer);
        var entry = Assert.Single((await reviewer.PreviewAsync(package, Token)).Value!.Items);
        var write = reviewer.WriteReviewedAsync(entry, Token);
        try
        {
            await paused.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var pending = Assert.Single((await deletion.DeleteAsync(host.Id, Token)).Error!.DeletionReview!.References);
            Assert.Equal(new ProfileReference(ProfileReferenceKind.ForwardRule, rule.Id, rule.Name), pending);
        }
        finally { paused.Continue.SetResult(); }
        Assert.True((await write).Succeeded);
        var rules = services.GetRequiredService<IPortForwardProfileRepository>();
        Assert.Equal(rule, Assert.Single((await rules.ListAsync(Token)).Value!));
        Assert.True((await rules.DeleteAsync(rule.Id, Token)).Succeeded);
        Assert.True((await deletion.DeleteAsync(host.Id, Token)).Succeeded);
        Assert.False((await reviewer.WriteReviewedAsync(entry, Token)).Succeeded);
        Assert.False((await importer.ImportAsync(package, new(ImportConflictResolution.Overwrite), Token)).Succeeded);
        Assert.Empty((await rules.ListAsync(Token)).Value!);
        var paired = package with { Sections = new Dictionary<string, string>(package.Sections)
            { ["profiles"] = JsonSerializer.Serialize(new[] { host }) } };
        Assert.Equal(2, (await importer.ImportAsync(paired, new(ImportConflictResolution.Overwrite), Token)).Value!.ImportedSections);
        Assert.Equal(rule, Assert.Single((await rules.ListAsync(Token)).Value!));
    }

    private sealed class PausedProfileList(ISshProfileRepository inner, bool pauseGet = false) : ISshProfileRepository
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<OperationResult<IReadOnlyList<SshProfile>>> ListAsync(CancellationToken token)
        {
            Ready.TrySetResult();
            await Continue.Task.WaitAsync(token);
            return await inner.ListAsync(token);
        }
        public async Task<OperationResult<SshProfile?>> GetAsync(SshProfileId id, CancellationToken token)
        {
            if (pauseGet)
            {
                Ready.TrySetResult();
                await Continue.Task.WaitAsync(token);
            }
            return await inner.GetAsync(id, token);
        }
        public Task<OperationResult> SaveAsync(SshProfile profile, CancellationToken token) => inner.SaveAsync(profile, token);
        public Task<OperationResult> DeleteAsync(SshProfileId id, CancellationToken token) => inner.DeleteAsync(id, token);
    }

    [Fact]
    public void PrivateKeyPreviewUsesTheAlgorithmAndFingerprintOfThePublicBlob()
    {
        using var services = Build();
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var pem = rsa.ExportRSAPrivateKeyPem();
        var inspector = services.GetRequiredService<AtomSSH.Core.Credentials.IPrivateKeyInspector>();
        var preview = inspector.Inspect(pem, null);
        Assert.True(preview.Succeeded, preview.Error?.Summary);
        Assert.Equal("ssh-rsa", preview.Value!.Algorithm);
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(pem));
        using var key = new Renci.SshNet.PrivateKeyFile(stream);
        var digest = System.Security.Cryptography.SHA256.HashData(key.HostKeyAlgorithms.First().Data);
        Assert.Equal("SHA256:" + Convert.ToBase64String(digest).TrimEnd('='), preview.Value.Fingerprint);
    }

    [PlatformKeychainFact]
    public async Task SavingVerifiedPassphrasePreservesKeyIdentityAcrossWritersAndFailures()
    {
        await using var first = Build();
        await using var second = Build();
        var credentials = first.GetRequiredService<ICredentialStore>();
        var peer = second.GetRequiredService<ICredentialStore>();
        var resolver = first.GetRequiredService<ICredentialResolver>();
        var phrases = first.GetRequiredService<IPrivateKeyPassphraseStore>();
        var reference = CredentialRef.New();
        var metadata = new CredentialMetadata(reference, CredentialKind.PrivateKey, "Test key", RequiresPassphrase: true);
        var phrase = Guid.NewGuid().ToString("N");
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var encryption = new System.Security.Cryptography.PbeParameters(
            System.Security.Cryptography.PbeEncryptionAlgorithm.Aes256Cbc, System.Security.Cryptography.HashAlgorithmName.SHA256, 10000);
        var key = new PrivateKeyCredentialMaterial(rsa.ExportEncryptedPkcs8PrivateKeyPem(phrase, encryption), null);
        Assert.True((await credentials.SaveAsync(metadata, key, Token)).Succeeded);
        await using var original = (await resolver.ResolveAsync(reference, Token)).Value!;
        var file = first.GetRequiredService<AtomSshDataDirectory>().CredentialSecretsFile;
        var before = await File.ReadAllBytesAsync(file);
        var obstructed = Directory.CreateDirectory(file + ".tmp");
        try
        {
            Assert.False((await phrases.RememberAsync(original, phrase, Token)).Succeeded);
            Assert.Equal(before, await File.ReadAllBytesAsync(file));
            Assert.True(Assert.Single((await peer.ListAsync(Token)).Value!).RequiresPassphrase);
        }
        finally { obstructed.Delete(); }
        Assert.True((await phrases.RememberAsync(original, phrase, Token)).Succeeded);
        var saved = await File.ReadAllBytesAsync(file);
        Assert.DoesNotContain(phrase, System.Text.Encoding.UTF8.GetString(saved));
        Assert.DoesNotContain(phrase, new PrivateKeyPassphrase(phrase, true).ToString());
        Assert.True((await phrases.RememberAsync(original, phrase, Token)).Succeeded);
        Assert.Equal(saved, await File.ReadAllBytesAsync(file));
        Assert.Equal(metadata with { RequiresPassphrase = false }, Assert.Single((await peer.ListAsync(Token)).Value!));
        using var other = System.Security.Cryptography.RSA.Create(2048);
        var replacement = new PrivateKeyCredentialMaterial(other.ExportEncryptedPkcs8PrivateKeyPem(phrase, encryption), null);
        Assert.True((await peer.SaveAsync(metadata, replacement, Token)).Succeeded);
        Assert.False((await phrases.RememberAsync(original, phrase, Token)).Succeeded);
        await using var current = (await resolver.ResolveAsync(reference, Token)).Value!;
        Assert.Equal(replacement, current.Material);
        Assert.True((await peer.DeleteAsync(reference, Token)).Succeeded);
        Assert.False((await phrases.RememberAsync(original, phrase, Token)).Succeeded);
        Assert.Empty((await credentials.ListAsync(Token)).Value!);
        Assert.False((await resolver.ResolveAsync(reference, Token)).Succeeded);
    }

    [PlatformKeychainFact]
    public async Task SystemKeychainCanReopenMaterialAfterRestartAndRebuild()
    {
        var protectedText = Guid.NewGuid().ToString("N");
        CredentialRef reference;
        await using (var services = Build())
        {
            var credentials = services.GetRequiredService<AtomSSH.Application.Credentials.CredentialAppService>();
            var added = await credentials.CreatePasswordAsync("Release fixture", protectedText, Token);
            Assert.True(added.Succeeded, added.Error?.Summary);
            reference = added.Value!.Ref;
        }
        await using var reopened = Build();
        var result = await reopened.GetRequiredService<ICredentialResolver>().ResolveAsync(reference, Token);
        Assert.True(result.Succeeded, result.Error?.Summary);
        await using (var lease = result.Value!)
            Assert.Equal(protectedText, Assert.IsType<AtomSSH.Core.Credentials.PasswordCredentialMaterial>(lease.Material).Password);
        var vault = reopened.GetRequiredService<IVaultAccess>();
        Assert.True((await vault.RebuildAsync([reference], Token)).Succeeded);
        Assert.False((await vault.HasMaterialAsync(reference, Token)).Value);
    }

    private sealed class PlatformKeychainFactAttribute : FactAttribute
    {
        public PlatformKeychainFactAttribute()
        {
            if (!OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("ATOMSSH_NATIVE_KEYCHAIN_TEST") != "1")
                Skip = "Requires a platform keychain service for the current user.";
        }
    }

    [Fact]
    public async Task PackagePreflightChecksAllSectionsAndRechecksEachSelectedItem()
    {
        await using var services = Build();
        var review = services.GetRequiredService<PackageReview>();
        var profiles = services.GetRequiredService<ISshProfileRepository>();
        var host = new SshProfile(SshProfileId.New(), "Build", new(new("build.invalid"), 22), "tester",
            SshAuthMethod.Password, CredentialRef.New(), null, null);
        var command = new CommandSnippet(CommandSnippetId.New(), "Working directory", "pwd");
        var sections = new Dictionary<string, string>
        {
            ["profiles"] = JsonSerializer.Serialize(new[] { host }),
            ["command-snippets"] = JsonSerializer.Serialize(new[] { command }),
            ["settings"] = "{}"
        };
        var package = new ImportExportPackage("1", DateTimeOffset.UtcNow, sections);
        Assert.False((await review.PreviewAsync(package, Token)).Succeeded);
        Assert.Empty((await profiles.ListAsync(Token)).Value!);

        sections.Remove("settings");
        var preview = await review.PreviewAsync(package, Token);
        Assert.True(preview.Succeeded, preview.Error?.Summary);
        var hostItem = Assert.Single(preview.Value!.Items, i => i.Section == "profiles");
        Assert.NotNull(hostItem.Warning);
        var commandItem = Assert.Single(preview.Value.Items, i => i.Section == "command-snippets");
        Assert.True((await profiles.SaveAsync(host with { Name = "Local edit" }, Token)).Succeeded);
        Assert.False((await review.WriteReviewedAsync(hostItem, Token)).Succeeded);
        Assert.Equal("Local edit", (await profiles.GetAsync(host.Id, Token)).Value!.Name);
        Assert.True((await review.WriteReviewedAsync(commandItem, Token)).Succeeded);
        Assert.Equal(command, Assert.Single((await services.GetRequiredService<ICommandSnippetRepository>().ListAsync(Token)).Value!));
    }

    [Fact]
    public async Task RecoverySkipsLiveOwnersAndRequiresVerificationAfterInterruptedCommit()
    {
        await using var services = Build();
        var store = services.GetRequiredService<ITransferStateStore>();
        var tasks = services.GetRequiredService<ITransferTaskStore>();
        var transfers = services.GetRequiredService<TransferAppService>();
        var host = SshProfileId.New();
        var task = new SftpTransferTask(TransferTaskId.New(), host, TransferDirection.Upload, new("source"),
            new("/final"), TransferOverwritePolicy.Rename, DateTimeOffset.UtcNow, TransferStatus.Pending);
        var queued = task with { Id = TransferTaskId.New() };
        Assert.True((await tasks.SaveAsync(task, Token)).Succeeded);
        Assert.True((await tasks.SaveAsync(queued, Token)).Succeeded);
        var orphan = new TransferProgress(queued.Id, 0, null, null, TransferStatus.Pending, Attempt: 1);
        Assert.True((await store.ReplaceAsync(null, orphan, Token)).Succeeded);
        Assert.False((await store.ReplaceAsync(null, orphan, Token)).Succeeded);
        using (var live = new TransferExecutionOwner(new(_directory.FullName)))
        {
            var committing = new TransferProgress(task.Id, 4, 4, null, TransferStatus.Running,
                Attempt: 1, CommitPending: true, ExecutionOwner: live.Id);
            Assert.True((await store.SaveAsync(committing, Token)).Succeeded);
            Assert.True((await transfers.RecoverInterruptedAsync(Token)).Succeeded);
            Assert.Contains(committing, (await store.ListAsync(Token)).Value!);
        }
        Assert.True((await transfers.RecoverInterruptedAsync(Token)).Succeeded);
        var queue = (await transfers.ListQueueAsync(Token)).Value!;
        var item = Assert.Single(queue, row => row.Progress.TaskId == task.Id);
        Assert.Equal(SshErrorKind.DeliveryUnconfirmed, item.Progress.LastError?.Kind);
        Assert.Equal(SshErrorKind.Network, Assert.Single(queue, row => row.Progress.TaskId == queued.Id).Progress.LastError?.Kind);
        Assert.True((await transfers.ConfirmDeliveryAsync(item, "/verified-final", Token)).Succeeded);
        Assert.False((await transfers.ConfirmDeliveryAsync(item, null, Token)).Succeeded);
        Assert.True((await transfers.ClearCompletedAsync(Token)).Succeeded);
        await using var restarted = Build();
        var visible = (await restarted.GetRequiredService<TransferAppService>().ListQueueAsync(Token)).Value!;
        Assert.Equal(queued.Id, Assert.Single(visible).Progress.TaskId);
        var stored = (await restarted.GetRequiredService<ITransferStateStore>().ListAsync(Token)).Value!;
        Assert.Equal("/verified-final", Assert.Single(stored, row => row.Hidden).DeliveredPath);
    }
}
