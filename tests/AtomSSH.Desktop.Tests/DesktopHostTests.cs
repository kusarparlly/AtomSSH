using System.Diagnostics;
using AtomSSH.Application.Sessions;
using AtomSSH.Core.Ports;
using AtomSSH.Desktop.Composition;
using AtomSSH.Infrastructure.Profiles;
using AtomSSH.Network.Routes;
using AtomSSH.Session.Connections;
using AtomSSH.Transfer.Scheduling;
using AtomUI.City.Core.Diagnostics;
using AtomUI.City.Core.Hosting;
using AtomUI.City.Core.Lifecycle;
using AtomUI.City.Core.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Desktop.Tests;

public sealed class DesktopHostTests : IDisposable
{
    private const string InvalidSettings = "invalid settings test fixture";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("AtomSSH.Desktop.Tests-");

    [Fact]
    public async Task HostResolvesProductionServicesAndStops()
    {
        var dataPath = Path.Combine(_directory.FullName, "data");
        await using var host = CreateTestHostBuilder(dataPath).Build();

        await host.StartAsync();

        Assert.Equal("AtomSSH", host.Context.ApplicationId);
        Assert.True(Directory.Exists(Path.Combine(dataPath, "logs")));
        Assert.NotNull(host.Services.GetRequiredService<SessionAppService>());
        Assert.IsType<JsonSshProfileRepository>(host.Services.GetRequiredService<ISshProfileRepository>());
        Assert.IsType<ConnectionRoutePlanner>(host.Services.GetRequiredService<IConnectionRoutePlanner>());
        var sessions = host.Services.GetRequiredService<ISshSessionRuntime>();
        Assert.IsNotType<FakeSshSessionRuntime>(sessions);
        Assert.Same(sessions, host.Services.GetRequiredService<ISshSessionFactory>());
        Assert.IsType<SftpTransferTaskScheduler>(host.Services.GetRequiredService<ITransferTaskScheduler>());

        var diagnostics = host.Services.GetRequiredService<IHostDiagnostics>();
        await host.StopAsync();

        Assert.Equal(LifecycleScopeState.Stopped, host.ApplicationScope?.State);
        Assert.Contains(diagnostics.Records, record => record.Code == HostDiagnosticIds.HostStarted);
        Assert.Contains(diagnostics.Records, record => record.Code == HostDiagnosticIds.HostStopped);
    }

    [Theory]
    [InlineData(false, "AtomSSH could not load its settings.")]
    [InlineData(true, "AtomSSH could not prepare its data directory.")]
    public async Task StartupFailureRollsBackAndKeepsDiagnosticsRedacted(bool useFileAsDirectory, string summary)
    {
        var dataPath = _directory.FullName;
        if (useFileAsDirectory)
        {
            dataPath = Path.Combine(dataPath, "file-instead-of-directory");
            await File.WriteAllTextAsync(dataPath, InvalidSettings);
        }
        else
        {
            await File.WriteAllTextAsync(Path.Combine(dataPath, "settings.json"), InvalidSettings);
        }

        var resource = new StartupResource();
        var builder = CreateTestHostBuilder(dataPath);
        builder.ConfigureServices(services => services.AddScoped(_ => resource));
        builder.ConfigureLifecycle(pipeline => pipeline.Use(LifecycleStages.ModuleInitialize, (context, next, _) =>
        {
            context.Services.GetRequiredService<StartupResource>();
            return next();
        }));
        await using var host = builder.Build();
        var diagnostics = host.Services.GetRequiredService<IHostDiagnostics>();

        var exception = await Assert.ThrowsAsync<DesktopStartupException>(() => host.StartAsync());

        Assert.Equal(summary, exception.Message);
        Assert.Equal(LifecycleScopeState.Stopped, host.ApplicationScope?.State);
        Assert.True(resource.Disposed);
        Assert.DoesNotContain(diagnostics.Records, record => record.Code == HostDiagnosticIds.HostStarted);
        var failure = Assert.Single(diagnostics.Records, record => record.Code == HostDiagnosticIds.HostStartFailed);
        Assert.All(failure.Context.Values.OfType<string>(), value =>
        {
            Assert.DoesNotContain(dataPath, value);
            Assert.DoesNotContain(InvalidSettings, value);
        });
    }

    [Fact]
    public async Task DesktopEntryPointRejectsCorruptSettingsBeforeOpeningWindow()
    {
        var dataPath = _directory.CreateSubdirectory("data").FullName;
        await File.WriteAllTextAsync(Path.Combine(dataPath, "settings.json"), InvalidSettings);

        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = _directory.FullName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(typeof(Program).Assembly.Location);
        startInfo.ArgumentList.Add($"--AtomSSH:DataDirectory={dataPath}");

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start Desktop.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }

            throw;
        }

        var standardOutput = await output;
        var standardError = await error;
        Assert.True(Directory.Exists(Path.Combine(dataPath, "logs")));
        Assert.Equal(1, process.ExitCode);
        Assert.Contains("AtomSSH could not load its settings.", standardError);
        Assert.DoesNotContain(dataPath, standardError + standardOutput);
        Assert.DoesNotContain(InvalidSettings, standardError + standardOutput);
    }

    public void Dispose() => _directory.Delete(recursive: true);

    [NativeWindowsFact]
    public async Task ClosingMainWindowStopsHostBeforeDispatcherExits()
    {
        var published = Environment.GetEnvironmentVariable("ATOMSSH_PUBLISHED_WINDOWS_LAUNCHER");
        var start = new ProcessStartInfo(published ?? Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _directory.FullName
        };
        if (published is null) start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add($"--AtomSSH:DataDirectory={_directory.FullName}");
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            while (!process.HasExited && process.MainWindowHandle == IntPtr.Zero)
            {
                await Task.Delay(80, deadline.Token);
                process.Refresh();
            }
            Assert.False(process.HasExited);
            Assert.Equal("AtomSSH", process.MainWindowTitle);
            Assert.True(process.CloseMainWindow());
            await process.WaitForExitAsync(deadline.Token);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    private sealed class NativeWindowsFactAttribute : FactAttribute
    {
        public NativeWindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("ATOMSSH_NATIVE_UI_TEST") != "1")
                Skip = "Requires an interactive Windows desktop and ATOMSSH_NATIVE_UI_TEST=1.";
        }
    }

    private static IApplicationHostBuilder CreateTestHostBuilder(string dataPath)
    {
        var builder = Program.CreateHostBuilder([]);
        // The test runner has its own entry assembly. The process test covers the generated root.
        builder.UseModule<AtomSSHDesktopModule>();
        builder.Configuration["AtomSSH:DataDirectory"] = dataPath;
        return builder;
    }

    private sealed class StartupResource : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
