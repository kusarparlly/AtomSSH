using AtomSSH.Application.DependencyInjection;
using AtomSSH.Application.Settings;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.DependencyInjection;
using AtomSSH.Network.DependencyInjection;
using AtomSSH.Session.DependencyInjection;
using AtomSSH.Transfer.DependencyInjection;
using AtomUI.City.Core.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Desktop.Composition;

[ApplicationModule]
public sealed class AtomSSHDesktopModule : ModuleBase
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAtomSSHInfrastructure();
        context.Services.AddAtomSSHNetwork();
        context.Services.AddAtomSSHSession();
        context.Services.AddAtomSSHTransfer();
        context.Services.AddAtomSSHApplication();
    }

    public override async ValueTask OnApplicationInitializationAsync(
        ApplicationInitializationContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var directory = context.Services.GetRequiredService<AtomSshDataDirectory>();
        if (!directory.EnsureCreated().Succeeded)
        {
            throw new DesktopStartupException("AtomSSH could not prepare its data directory.");
        }

        var settings = await context.Services.GetRequiredService<SettingsAppService>()
            .GetAsync(cancellationToken).ConfigureAwait(false);
        if (!settings.Succeeded)
        {
            throw new DesktopStartupException("AtomSSH could not load its settings.");
        }
    }
}
