using System.Diagnostics;
using AtomSSH.Core.Network;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.NetworkInventory;
using AtomSSH.Infrastructure.Profiles;

namespace AtomSSH.Infrastructure.Tests;

public sealed class HostCatalogCrashTests
{
    // VSTest loads this assembly normally. Only the separately launched writer
    // enters Main, so killing it cannot terminate the test runner.
    public static async Task<int> Main(string[] args)
    {
        if (args is not ["--delete-host", var path, var id]) return 2;
        var store = new JsonSshProfileRepository(new(path));
        var write = store.DeleteAsync(new(Guid.Parse(id)), CancellationToken.None);
        Console.WriteLine("submitted");
        var result = await write;
        Console.WriteLine(result.Succeeded ? "committed" : result.Error!.Summary);
        Console.ReadLine();
        return result.Succeeded ? 0 : 1;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminatingTheWriterLeavesOneCompleteHostAndProxySnapshot(bool afterCommit)
    {
        var root = Directory.CreateTempSubdirectory("AtomSSH.HostCatalog-");
        try
        {
            var directory = new AtomSshDataDirectory(root.FullName);
            var profiles = new JsonSshProfileRepository(directory);
            var proxies = new JsonProxyRepository(directory);
            var host = new SshProfile(SshProfileId.New(), "Target", new(new("target.invalid"), 22), "ops",
                SshAuthMethod.Password, CredentialRef.New(), null, null);
            var kept = host with { Id = SshProfileId.New(), Name = "Survivor" };
            var proxy = new ProxyProfile(Guid.NewGuid(), "Proxy", ProxyProtocol.Socks5, "localhost", 1080);
            var token = CancellationToken.None;
            Assert.True((await profiles.SaveManyAsync([host, kept], token)).Succeeded);
            Assert.True((await proxies.SaveAsync(proxy, token)).Succeeded);
            Assert.True((await proxies.BindAsync(host.Id, proxy.Id, token)).Succeeded);
            Assert.True((await proxies.BindAsync(kept.Id, proxy.Id, token)).Succeeded);
            using (var gate = afterCommit ? null : new FileStream(directory.ProfilesFile + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var assembly = typeof(HostCatalogCrashTests).Assembly.Location;
                var appHost = Path.Combine(Path.GetDirectoryName(assembly)!, Path.GetFileNameWithoutExtension(assembly) +
                    (OperatingSystem.IsWindows() ? ".exe" : ""));
                var start = new ProcessStartInfo(File.Exists(appHost) ? appHost : Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
                };
                if (start.FileName != appHost) start.ArgumentList.Add(assembly);
                start.ArgumentList.Add("--delete-host");
                start.ArgumentList.Add(root.FullName);
                start.ArgumentList.Add(host.Id.Value.ToString());
                using var child = Process.Start(start)!;
                try
                {
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    Assert.Equal("submitted", await child.StandardOutput.ReadLineAsync(deadline.Token));
                    if (afterCommit) Assert.Equal("committed", await child.StandardOutput.ReadLineAsync(deadline.Token));
                    Assert.False(child.HasExited);
                }
                finally
                {
                    if (!child.HasExited) child.Kill(entireProcessTree: true);
                    await child.WaitForExitAsync();
                }
            }
            var reopened = new JsonSshProfileRepository(directory);
            var target = await reopened.GetAsync(host.Id, token);
            Assert.True(target.Succeeded);
            Assert.Equal(!afterCommit, target.Value is not null);
            Assert.Equal(kept, (await reopened.GetAsync(kept.Id, token)).Value);
            var catalog = (await new JsonProxyRepository(directory).ReadAsync(token)).Value!;
            Assert.Equal(!afterCommit, catalog.HostBindings.ContainsKey(host.Id.Value));
            Assert.Equal(proxy.Id, catalog.HostBindings[kept.Id.Value]);
            Assert.Equal(proxy, Assert.Single(catalog.Proxies));
        }
        finally { root.Delete(true); }
    }
}
