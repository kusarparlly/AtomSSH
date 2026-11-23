using AtomSSH.Desktop.Composition;
using AtomSSH.Infrastructure.Configuration;
using AtomUI.City.Core.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AtomSSH.Desktop;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            await using var host = CreateHostBuilder(args).Build();
            await host.StartAsync().ConfigureAwait(false);
            await host.StopAsync().ConfigureAwait(false);
            return 0;
        }
        catch (DesktopStartupException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("The AtomSSH desktop host could not complete its lifecycle.");
            return 1;
        }
    }

    internal static IApplicationHostBuilder CreateHostBuilder(string[] args)
    {
        var builder = ApplicationHost.CreateBuilder(args);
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
