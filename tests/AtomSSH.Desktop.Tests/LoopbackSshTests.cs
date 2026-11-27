using System.Net;
using System.Net.Sockets;
using System.Text;
using AtomSSH.Application.Credentials;
using AtomSSH.Core.Credentials;
using AtomSSH.Application.PortForwarding;
using AtomSSH.Application.Profiles;
using AtomSSH.Application.Sessions;
using AtomSSH.Application.Sftp;
using AtomSSH.Application.Transfers;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Desktop.Composition;
using AtomUI.City.Core.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Desktop.Tests;

public sealed class LoopbackSshTests
{
    private sealed class WaitingForPassphrase : IPrivateKeyInteraction
    {
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<PrivateKeyPassphrase?> RequestPassphraseAsync(string host, bool previousPhraseRejected, CancellationToken token)
        {
            Requested.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return null;
        }
    }

    [LoopbackFact]
    public async Task ClosingTransportReleasesPendingPassphraseAndCredentialLease()
    {
        var folder = Directory.CreateTempSubdirectory("AtomSSH.Authentication-");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = deadline.Token;
        try
        {
            var interaction = new WaitingForPassphrase();
            var builder = Program.CreateHostBuilder([]);
            builder.UseModule<AtomSSHDesktopModule>();
            builder.Configuration["AtomSSH:DataDirectory"] = folder.FullName;
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IPrivateKeyInteraction>(interaction);
                services.AddSingleton<ICredentialResolver>(sp => new CountingResolver(sp.GetRequiredService<AtomSSH.Infrastructure.Credentials.LocalCredentialStore>()));
            });
            await using var host = builder.Build();
            await host.StartAsync(token);
            var resolver = Assert.IsType<CountingResolver>(host.Services.GetRequiredService<ICredentialResolver>());
            var sessions = host.Services.GetRequiredService<SessionAppService>();
            Task<Core.Results.OperationResult<SshSessionInstanceId>> attempt;
            using (var server = new LoopbackServer(folder.FullName))
            {
                using var rsa = System.Security.Cryptography.RSA.Create(2048);
                await File.WriteAllTextAsync(Path.Combine(folder.FullName, "authorized.pub"), rsa.ExportSubjectPublicKeyInfoPem(), token);
                var pem = rsa.ExportEncryptedPkcs8PrivateKeyPem(Guid.NewGuid().ToString("N"), new System.Security.Cryptography.PbeParameters(
                    System.Security.Cryptography.PbeEncryptionAlgorithm.Aes256Cbc, System.Security.Cryptography.HashAlgorithmName.SHA256, 10000));
                var key = await host.Services.GetRequiredService<CredentialAppService>().ImportPrivateKeyAsync("Test", pem, null, token, requiresPassphrase: true);
                Assert.True(key.Succeeded);
                var profile = new SshProfile(SshProfileId.New(), "Interrupted", new(new("127.0.0.1"), server.Port), "operator",
                    SshAuthMethod.PrivateKey, key.Value!.Ref, null, null);
                Assert.True((await host.Services.GetRequiredService<ProfileAppService>().SaveAsync(profile, token)).Succeeded);
                var first = await sessions.OpenTerminalAsync(profile.Id, token);
                Assert.True((await sessions.ConfirmHostKeyAsync(first.Error!.HostKey!, token)).Succeeded);
                attempt = sessions.OpenTerminalAsync(profile.Id, token);
                await interaction.Requested.Task.WaitAsync(token);
                Assert.Equal(1, resolver.LeasesInUse);
            }
            var result = await attempt.WaitAsync(token);
            Assert.Equal(Core.Results.SshErrorKind.Network, result.Error?.Kind);
            Assert.Equal(0, resolver.LeasesInUse);
            Assert.False(File.Exists(Path.Combine(folder.FullName, "logins.txt")));
            await host.StopAsync(token);
        }
        finally { folder.Delete(true); }
    }

    [LoopbackFact]
    public async Task TwoJumpHostsAndTargetRequireSeparateFingerprintDecisions()
    {
        var folder = Directory.CreateTempSubdirectory("AtomSSH.MultiHop-");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = deadline.Token;
        try
        {
            using var target = new LoopbackServer(folder.CreateSubdirectory("target").FullName);
            using var inner = new LoopbackServer(folder.CreateSubdirectory("inner").FullName, target);
            using var outer = new LoopbackServer(folder.CreateSubdirectory("outer").FullName, inner);
            var builder = Program.CreateHostBuilder([]);
            builder.UseModule<AtomSSHDesktopModule>();
            builder.Configuration["AtomSSH:DataDirectory"] = folder.FullName;
            builder.ConfigureServices(services => services.AddSingleton<ICredentialResolver>(sp =>
                new CountingResolver(sp.GetRequiredService<AtomSSH.Infrastructure.Credentials.LocalCredentialStore>())));
            await using var host = builder.Build();
            await host.StartAsync(token);
            var services = host.Services;
            var calls = Assert.IsType<CountingResolver>(services.GetRequiredService<ICredentialResolver>());
            var profiles = services.GetRequiredService<ProfileAppService>();
            async Task<SshProfile> Profile(string name, LoopbackServer server, SshProfile? jump = null)
            {
                var credential = await services.GetRequiredService<CredentialAppService>().CreatePasswordAsync(name, "loopback-test-only", token);
                Assert.True(credential.Succeeded);
                return new(SshProfileId.New(), name, new(new("127.0.0.1"), server.Port), "operator",
                    SshAuthMethod.Password, credential.Value!.Ref, null, null, jump?.Id);
            }
            var first = await Profile("Entry", outer);
            var second = await Profile("Second jump", inner, first);
            var last = await Profile("Destination", target, second);
            foreach (var profile in new[] { first, second, last })
                Assert.True((await profiles.SaveAsync(profile, token)).Succeeded);

            var sessions = services.GetRequiredService<SessionAppService>();
            var fingerprints = new HashSet<HostKeyFingerprint>();
            var attempts = new HashSet<Guid>();
            foreach (var profile in new[] { first, second, last })
            {
                var before = calls.Requests.Count;
                var blocked = await sessions.OpenTerminalAsync(last.Id, token);
                Assert.False(blocked.Succeeded);
                var key = Assert.IsType<HostKeyObservation>(blocked.Error!.HostKey);
                Assert.Equal(profile.Endpoint, key.Endpoint);
                Assert.Equal(profile == last ? NetworkNodeRole.Target : NetworkNodeRole.JumpHost, key.NodeRole);
                Assert.True(attempts.Add(key.AttemptId) && fingerprints.Add(key.Fingerprint));
                Assert.Equal(HostKeyComparison.FirstSeen, key.Comparison);
                var trustedNodes = new[] { first, second, last }.TakeWhile(node => node != profile);
                Assert.Equal(trustedNodes.Select(node => node.CredentialRef!.Value), calls.Requests.Skip(before));
                Assert.Equal(0, calls.LeasesInUse);
                Assert.False(File.Exists(target.LoginLog));
                Assert.True((await sessions.ConfirmHostKeyAsync(key, token)).Succeeded);
            }
            var connected = await sessions.OpenTerminalAsync(last.Id, token);
            Assert.True(connected.Succeeded, connected.Error?.Summary);
            Assert.Equal(new[] { first.CredentialRef!.Value, second.CredentialRef!.Value, last.CredentialRef!.Value }, calls.Requests.TakeLast(3));
            Assert.Equal(0, calls.LeasesInUse);
            var snapshot = await sessions.GetSnapshotAsync(connected.Value, token);
            Assert.Equal(new[] { first.Id, second.Id }, snapshot.Value!.Route!.JumpHosts.Select(hop => hop.ProfileId));
            Assert.Single(await File.ReadAllLinesAsync(target.LoginLog, token));
            Assert.True((await sessions.CloseAsync(connected.Value, token)).Succeeded);
            await host.StopAsync(token);
        }
        finally { folder.Delete(true); }
    }

    private sealed class CountingResolver(ICredentialResolver inner) : ICredentialResolver
    {
        public System.Collections.Concurrent.ConcurrentQueue<CredentialRef> Requests { get; } = new();
        public int LeasesInUse;
        public async Task<Core.Results.OperationResult<CredentialLease>> ResolveAsync(CredentialRef id, CancellationToken token)
        {
            Requests.Enqueue(id);
            var result = await inner.ResolveAsync(id, token);
            if (!result.Succeeded) return result;
            var original = result.Value!;
            Interlocked.Increment(ref LeasesInUse);
            return Core.Results.OperationResult<CredentialLease>.Success(original with { ReleaseAsync = async () =>
            {
                await original.DisposeAsync();
                Interlocked.Decrement(ref LeasesInUse);
            } });
        }
    }

    [LoopbackFact]
    public async Task VerifiedTerminalAndIndependentSftpKeepSeparateConnections()
    {
        var folder = Directory.CreateTempSubdirectory("AtomSSH.Loopback-");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        try
        {
            using var server = new LoopbackServer(folder.FullName);
            var builder = Program.CreateHostBuilder([]);
            builder.UseModule<AtomSSHDesktopModule>();
            builder.Configuration["AtomSSH:DataDirectory"] = folder.FullName;
            await using var host = builder.Build();
            await host.StartAsync(token);
            var services = host.Services;
            var credential = await services.GetRequiredService<CredentialAppService>()
                .CreatePasswordAsync("Loopback", "loopback-test-only", token);
            Assert.True(credential.Succeeded);
            var profile = new SshProfile(SshProfileId.New(), "Loopback",
                new SshEndpoint(new HostName(IPAddress.Loopback.ToString()), server.Port), "operator",
                SshAuthMethod.Password, credential.Value!.Ref, null, null);
            Assert.True((await services.GetRequiredService<ProfileAppService>().SaveAsync(profile, token)).Succeeded);
            var sessions = services.GetRequiredService<SessionAppService>();
            var first = await sessions.OpenTerminalAsync(profile.Id, token);
            Assert.False(first.Succeeded);
            var observation = Assert.IsType<HostKeyObservation>(first.Error!.HostKey);
            Assert.Equal(HostKeyComparison.FirstSeen, observation.Comparison);
            Assert.Equal(profile.Endpoint, observation.Endpoint);
            Assert.True((await sessions.ConfirmHostKeyAsync(observation, token)).Succeeded);
            Assert.False((await sessions.ConfirmHostKeyAsync(observation, token)).Succeeded);
            var connected = await sessions.OpenTerminalAsync(profile.Id, token);
            Assert.True(connected.Succeeded, connected.Error?.Summary);
            var sftp = services.GetRequiredService<SftpAppService>();
            var snapshot = await sessions.GetSnapshotAsync(connected.Value, token);
            var opened = await sftp.OpenAsync(profile.Id, snapshot.Value!.Route, token);
            Assert.True(opened.Succeeded, opened.Error?.Detail);
            using var browser = opened.Value!;
            var profiles = services.GetRequiredService<ProfileAppService>();
            var forwards = services.GetRequiredService<PortForwardAppService>();
            using var freePort = new TcpListener(IPAddress.Loopback, 0);
            freePort.Start();
            var port = ((IPEndPoint)freePort.LocalEndpoint).Port;
            freePort.Stop();
            var rule = new PortForwardProfile(Guid.NewGuid(), "Session forward", profile.Id, PortForwardKind.Local,
                new("127.0.0.1", port), new("127.0.0.1", server.Port), PortForwardLifetime.Session);
            var forwarding = await forwards.StartAsync(rule, token, connected.Value);
            Assert.True(forwarding.Succeeded, forwarding.Error?.Summary);
            var browserId = Assert.Single(services.GetRequiredService<ISftpBrowser>().GetActiveBrowserIds(profile.Id));
            try
            {
                var active = (await profiles.DeleteAsync(profile.Id, token)).Error!.DeletionReview!.References;
                Assert.Equal(3, active.Count);
                Assert.Contains(active, item => item.Kind == ProfileReferenceKind.SshSession && item.Id == connected.Value.Value);
                Assert.Contains(active, item => item.Kind == ProfileReferenceKind.SftpBrowser && item.Id == browserId);
                Assert.Contains(active, item => item.Kind == ProfileReferenceKind.ForwardInstance && item.Id == forwarding.Value.Value);
                var foreign = await ProfilePeerWorker.RunAsync("delete", folder, profile.Id);
                Assert.Equal(active.Select(item => (item.Kind, item.Id)).Order(), foreign.References.Select(item => (item.Kind, item.Id)).Order());
                var files = await browser.ListAsync(browser.Home, token);
                Assert.Contains(files.Value!, file => file.Name == "fixture.txt");
                using (var cancelled = new CancellationTokenSource())
                {
                    cancelled.Cancel();
                    var interrupted = await browser.ListAsync(browser.Home, cancelled.Token);
                    Assert.False(interrupted.Succeeded);
                }
                var channel = (await sessions.GetChannelAsync(connected.Value, token)).Value!;
                Assert.True((await channel.ResizeAsync(new TerminalSize(100, 35), token)).Succeeded);
                var sent = await channel.SendAsync("hello\n"u8.ToArray(), token);
                Assert.True(sent.Succeeded, sent.Error?.Detail);
                var output = new StringBuilder();
                var bytes = new byte[1024];
                while (!output.ToString().Contains("received: hello", StringComparison.Ordinal))
                {
                    var read = await channel.ReadAsync(bytes, token);
                    Assert.True(read.Succeeded && read.Value > 0, read.Error?.Summary);
                    output.Append(Encoding.UTF8.GetString(bytes, 0, read.Value));
                }
                Assert.Contains("atomssh-pty-ready", output.ToString());
                var split = await sessions.OpenSplitAsync(connected.Value, new TerminalSize(90, 30), token);
                Assert.True(split.Succeeded, split.Error?.Detail);
                Assert.NotEqual(channel.Id, split.Value!.Id);
                Assert.Equal(channel.SessionId, split.Value.SessionId);
                Assert.True((await sessions.CloseChannelAsync(connected.Value, channel.Id, token)).Succeeded);
                Assert.True((await split.Value.SendAsync("second-pane\n"u8.ToArray(), token)).Succeeded);
                output.Clear();
                while (!output.ToString().Contains("received: second-pane", StringComparison.Ordinal))
                {
                    var read = await split.Value.ReadAsync(bytes, token).WaitAsync(token);
                    Assert.True(read.Succeeded && read.Value > 0, read.Error?.Summary);
                    output.Append(Encoding.UTF8.GetString(bytes, 0, read.Value));
                }
                Assert.True((await sessions.CloseChannelAsync(connected.Value, split.Value.Id, token)).Succeeded);
                Assert.Equal(SshSessionState.Connected, (await sessions.GetSnapshotAsync(connected.Value, token)).Value!.State);
                var stopped = await Task.WhenAll(forwards.StopAsync(forwarding.Value, token), forwards.StopAsync(forwarding.Value, token));
                Assert.All(stopped, result => Assert.True(result.Succeeded, result.Error?.Summary));
                Assert.False((await sessions.GetSnapshotAsync(connected.Value, token)).Succeeded);
            }
            finally
            {
                await forwards.StopAsync(forwarding.Value, CancellationToken.None);
                await sessions.CloseAsync(connected.Value, CancellationToken.None);
            }
            var created = new RemotePath("/created");
            var renamed = new RemotePath("/renamed");
            Assert.True((await browser.CreateDirectoryAsync(created, token)).Succeeded);
            Assert.True((await browser.RenameAsync(created, renamed, token)).Succeeded);
            var afterTerminalClosed = await browser.ListAsync(browser.Home, token);
            Assert.Contains(afterTerminalClosed.Value!, file => file.Name == "renamed");
            Assert.True((await browser.DeleteAsync(renamed, token)).Succeeded);
            Assert.Equal(2, (await File.ReadAllLinesAsync(server.LoginLog, token)).Length);
            var remaining = Assert.Single((await profiles.DeleteAsync(profile.Id, token)).Error!.DeletionReview!.References);
            Assert.Equal((ProfileReferenceKind.SftpBrowser, browserId), (remaining.Kind, remaining.Id));
            Assert.Equal(remaining, Assert.Single((await ProfilePeerWorker.RunAsync("delete", folder, profile.Id)).References));
            browser.Dispose();
            await VerifyFileDeliveryAsync(services, profile, snapshot.Value.Route!, folder, token);
            Assert.True((await ProfilePeerWorker.RunAsync("delete", folder, profile.Id)).Succeeded);
            await host.StopAsync(token);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static async Task VerifyFileDeliveryAsync(IServiceProvider services, SshProfile profile, ConnectionRoute route,
        DirectoryInfo folder, CancellationToken token)
    {
        var adapter = services.GetRequiredService<ISftpFileTransfer>();
        var target = new RemotePath("/fixture.txt");
        var opened = await adapter.OpenWriteAsync(profile, route, target, TransferOverwritePolicy.Overwrite, token);
        Assert.True(opened.Succeeded, opened.Error?.Detail);
        await using (var partial = opened.Value!)
        {
            await partial.Stream.WriteAsync("partial data"u8.ToArray(), token);
            var cancelled = await partial.CommitAsync(new CancellationToken(canceled: true));
            Assert.False(cancelled.Succeeded);
        }
        var local = new LocalPath(Path.Combine(folder.FullName, "fixture.txt"));
        var downloaded = await adapter.DownloadAsync(profile, route, target, local, TransferOverwritePolicy.FailIfExists, token);
        Assert.True(downloaded.Succeeded, downloaded.Error?.Detail);
        Assert.Equal("AtomSSH", await File.ReadAllTextAsync(local.Value, token));
        await File.WriteAllTextAsync(local.Value, "X", token);
        var uploaded = await adapter.UploadAsync(profile, route, local, target, TransferOverwritePolicy.Rename, token);
        Assert.True(uploaded.Succeeded, uploaded.Error?.Detail);
        Assert.Equal("/fixture (1).txt", uploaded.Value!.Path);
        var overwritten = await adapter.UploadAsync(profile, route, local, target, TransferOverwritePolicy.Overwrite, token);
        Assert.True(overwritten.Succeeded, overwritten.Error?.Detail);

        var queue = services.GetRequiredService<TransferAppService>();
        var task = new SftpTransferTask(TransferTaskId.New(), profile.Id, TransferDirection.Download, local, target,
            TransferOverwritePolicy.Rename, DateTimeOffset.UtcNow, TransferStatus.Pending);
        Assert.True((await queue.CreateSftpTransferAsync(task, token)).Succeeded);
        var final = await AwaitDeliveryAsync(queue, task.Id, token);
        Assert.Equal(TransferStatus.Succeeded, final.Status);
        Assert.Equal(1, final.BytesTransferred);
        Assert.Equal(Path.Combine(folder.FullName, "fixture (1).txt"), final.DeliveredPath);
        Assert.Equal("X", await File.ReadAllTextAsync(final.DeliveredPath!, token));
        var listing = await services.GetRequiredService<SftpAppService>().ListAsync(profile.Id, new RemotePath("/"), token);
        Assert.DoesNotContain(listing.Value!, file => file.Name.EndsWith(".part", StringComparison.Ordinal));

        using var second = new LoopbackServer(folder.CreateSubdirectory("target").FullName);
        var other = profile with { Id = SshProfileId.New(), Name = "Target", Endpoint = profile.Endpoint with { Port = second.Port } };
        Assert.True((await services.GetRequiredService<ProfileAppService>().SaveAsync(other, token)).Succeeded);
        var sftp = services.GetRequiredService<SftpAppService>();
        var first = await sftp.OpenAsync(other.Id, null, token);
        Assert.Equal(other.Endpoint, first.Error!.HostKey!.Endpoint);
        Assert.True((await services.GetRequiredService<SessionAppService>().ConfirmHostKeyAsync(first.Error.HostKey, token)).Succeeded);
        var copy = new RemoteCopyTask(TransferTaskId.New(), profile.Id, other.Id, target, target, RemoteCopyMode.LocalRelay,
            TransferOverwritePolicy.Rename, DateTimeOffset.UtcNow, TransferStatus.Pending);
        Assert.True((await queue.CreateRemoteCopyAsync(copy, token, route)).Succeeded);
        var relayed = await AwaitDeliveryAsync(queue, copy.Id, token);
        Assert.Equal(TransferStatus.Succeeded, relayed.Status);
        Assert.Equal("/fixture (1).txt", relayed.DeliveredPath);
        var copyLocal = new LocalPath(Path.Combine(folder.FullName, "relayed.txt"));
        var actual = await adapter.DownloadAsync(other, new ConnectionRoute(ConnectionRouteKind.Direct, other.Endpoint, []),
            new RemotePath(relayed.DeliveredPath!), copyLocal, TransferOverwritePolicy.FailIfExists, token);
        Assert.True(actual.Succeeded, actual.Error?.Detail);
        Assert.Equal("X", await File.ReadAllTextAsync(copyLocal.Value, token));
    }

    private static async Task<TransferProgress> AwaitDeliveryAsync(TransferAppService queue, TransferTaskId id, CancellationToken token)
    {
        while (true)
        {
            var rows = await queue.ListStateAsync(token);
            var current = rows.Value!.Single(row => row.TaskId == id);
            if (current.Status is not (TransferStatus.Pending or TransferStatus.Running)) return current;
            await Task.Delay(10, token);
        }
    }

    private sealed class LoopbackFactAttribute : FactAttribute
    {
        public LoopbackFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(LoopbackServer.Python))
                Skip = "Set ATOMSSH_SSH_FIXTURE_PYTHON to a Python interpreter with asyncssh installed.";
        }
    }
}
