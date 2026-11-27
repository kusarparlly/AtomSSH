using AtomSSH.Desktop.Composition;
using AtomSSH.Infrastructure.Configuration;
using AtomUI.City.Core.Hosting;
using AtomUI.City.Core.Modularity;
using AtomUI.City.Presentation;
using AtomUI.City.EventBus;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AtomSSH.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            using var host = CreateHostBuilder(args).Build();
            host.StartAsync().GetAwaiter().GetResult();
            try
            {
                var application = AppBuilder.Configure(() => new DesktopApplication(host))
                    .UsePlatformDetect()
                    .SetupWithClassicDesktopLifetime(args, lifetime => lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown);
                var lifetime = (ClassicDesktopStyleApplicationLifetime)application.Instance!.ApplicationLifetime!;
                var mainWindow = (Hosts.HostLibraryWindow)lifetime.MainWindow!;
                mainWindow.Closed += async (_, _) =>
                {
                    // City releases window-owned resources on the live Avalonia dispatcher.
                    var exitCode = 0;
                    try
                    {
                        await mainWindow.WindowCleanup;
                        await host.StopAsync();
                    }
                    catch (Exception) { exitCode = 1; }
                    lifetime.Shutdown(exitCode);
                };
                return lifetime.Start();
            }
            finally
            {
                host.StopAsync().GetAwaiter().GetResult();
            }
        }
        catch (DesktopStartupException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (Exception exception)
        {
            var cause = exception.GetBaseException();
            var frames = new System.Diagnostics.StackTrace(cause).GetFrames()
                .Take(5).Select(frame => frame.GetMethod()).Where(method => method is not null)
                .Select(method => $"{method!.DeclaringType?.FullName}.{method.Name}");
            Console.Error.WriteLine($"The AtomSSH desktop host could not complete its lifecycle. {cause.GetType().Name} · {string.Join(" → ", frames)}");
            return 1;
        }
    }

    internal static IApplicationHostBuilder CreateHostBuilder(string[] args)
    {
        // City reads the physical special folder while building its application context.
        // A new Linux desktop account can have an XDG data path that does not exist yet.
        if (OperatingSystem.IsLinux())
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        var builder = ApplicationHost.CreateBuilder(args);
        builder.UseModule<PresentationModule>();
        builder.UseModule<EventBusModule>();
        builder.ConfigureHost(options =>
        {
            options.ApplicationId = "AtomSSH";
            options.ApplicationName = "AtomSSH";
        });
        builder.UseDefaultServiceProvider(options =>
        {
            options.ValidateOnBuild = true;
            options.ValidateScopes = true;
        });
        builder.ConfigureServices(services =>
        {
            var dataDirectory = builder.Configuration["AtomSSH:DataDirectory"];
            if (!string.IsNullOrWhiteSpace(dataDirectory))
            {
                services.Replace(ServiceDescriptor.Singleton(new AtomSshDataDirectory(dataDirectory)));
            }
        });

        return builder;
    }
}
