using System.Diagnostics;
using System.Text.Json;
using AtomSSH.Application.DependencyInjection;
using AtomSSH.Application.Monitoring;
using AtomSSH.Application.Profiles;
using AtomSSH.Application.Sftp;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.DependencyInjection;
using AtomSSH.Network.DependencyInjection;
using AtomSSH.Session.DependencyInjection;
using AtomSSH.Transfer.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Desktop.Tests;

public static class ProfilePeerWorker
{
    internal sealed record Reply(bool Succeeded, bool Retryable, ProfileReference[] References);

    [STAThread]
    public static async Task<int> Main(string[] args)
    {
        if (args is ["--native-window"])
        {
            if (string.IsNullOrWhiteSpace(LoopbackServer.Python))
                throw new InvalidOperationException("Set ATOMSSH_SSH_FIXTURE_PYTHON for the native window and SSH regression.");
            Environment.SetEnvironmentVariable("ATOMSSH_NATIVE_UI_TEST", "1");
            // AppKit requires the desktop event loop on the process main thread.
            HostLibraryWindowTests.RunScenario();
            return 0;
        }
        if (args is not ["--profile-peer", var command, var directory, var id]) return 2;
        var host = new SshProfileId(Guid.Parse(id));
        await using var services = new ServiceCollection().AddSingleton(new AtomSshDataDirectory(directory))
            .AddAtomSSHInfrastructure().AddAtomSSHNetwork().AddAtomSSHSession().AddAtomSSHFakeSession()
            .AddAtomSSHTransfer().AddAtomSSHApplication().BuildServiceProvider();
        var token = CancellationToken.None;
        OperationResult result;
        switch (command)
        {
            case "delete":
                result = await services.GetRequiredService<ProfileAppService>().DeleteAsync(host, token);
                break;
            case "save-panel":
                result = await services.GetRequiredService<MonitorAppService>().SaveAsync(
                    new(Guid.NewGuid(), "Other process", true, 75, new() { [host.Value] = null }), false, token);
                break;
            case "hold-browser":
                var browser = await services.GetRequiredService<SftpAppService>().OpenAsync(host, null, token);
                if (!browser.Succeeded) return 3;
                using (browser.Value)
                {
                    Console.WriteLine(services.GetRequiredService<ISftpBrowser>().GetActiveBrowserIds(host).Single());
                    Console.ReadLine();
                }
                return 0;
            case "unresponsive":
                var registry = services.GetRequiredService<IProfileReferencePeers>();
                if (!registry.Listen(async (_, ct) =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    return OperationResult<HostProfileUse[]>.Success([]);
                }).Succeeded) return 3;
                Console.WriteLine("ready");
                Console.ReadLine();
                return 0;
            default: return 2;
        }
        Console.WriteLine(JsonSerializer.Serialize(new Reply(result.Succeeded, result.Error?.IsRetryable == true,
            result.Error?.DeletionReview?.References.ToArray() ?? [])));
        return 0;
    }

    internal static Process Start(string command, DirectoryInfo directory, SshProfileId host)
    {
        var assembly = typeof(ProfilePeerWorker).Assembly.Location;
        var appHost = Path.ChangeExtension(assembly, OperatingSystem.IsWindows() ? ".exe" : null);
        var executable = Environment.GetEnvironmentVariable("ATOMSSH_PROFILE_TEST_WORKER") ??
            (File.Exists(appHost) ? appHost : null);
        var start = new ProcessStartInfo(executable ?? Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true, UseShellExecute = false
        };
        if (executable is null) start.ArgumentList.Add(assembly);
        foreach (var arg in new[] { "--profile-peer", command, directory.FullName, host.Value.ToString() }) start.ArgumentList.Add(arg);
        return Process.Start(start)!;
    }

    internal static async Task<Reply> RunAsync(string command, DirectoryInfo directory, SshProfileId host)
    {
        using var child = Start(command, directory, host);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var response = await child.StandardOutput.ReadLineAsync(timeout.Token);
            await child.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, child.ExitCode);
            return JsonSerializer.Deserialize<Reply>(Assert.IsType<string>(response))!;
        }
        finally { await StopAsync(child); }
    }

    internal static async Task StopAsync(Process child)
    {
        if (!child.HasExited) child.Kill(entireProcessTree: true);
        await child.WaitForExitAsync().ConfigureAwait(false);
    }
}
