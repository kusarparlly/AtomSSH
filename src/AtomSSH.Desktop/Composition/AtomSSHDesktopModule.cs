using AtomSSH.Application.DependencyInjection;
using AtomSSH.Application.Settings;
using AtomSSH.Application.Transfers;
using AtomSSH.Core.Ports;
using AtomSSH.Desktop.Transfers;
using AtomUI.City.EventBus;
using AtomUI.City.State;
using AtomUI.City.Routing;
using System.Collections.Immutable;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.DependencyInjection;
using AtomSSH.Desktop.Hosts;
using AtomSSH.Desktop.Localization;
using AtomUI.City.Localization;
using System.Globalization;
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
        context.Services.AddState();
        context.Services.AddRouting(AtomUI.City.Generated.GeneratedRoutingRouteManifest.CreateDescriptors());
        context.Services.AddAtomSSHInfrastructure();
        context.Services.AddAtomSSHNetwork();
        context.Services.AddAtomSSHSession();
        context.Services.AddAtomSSHTransfer();
        context.Services.AddAtomSSHApplication();
        context.Services.AddScoped<HostLibraryViewModel>();
        context.Services.AddSingleton<DesktopSecretInteraction>();
        context.Services.AddSingleton<AtomSSH.Core.Network.IConnectionRouteChoice>(sp => sp.GetRequiredService<DesktopSecretInteraction>());
        context.Services.AddSingleton<IVaultInteraction>(sp => sp.GetRequiredService<DesktopSecretInteraction>());
        context.Services.AddSingleton<AtomSSH.Core.Credentials.IPrivateKeyInteraction>(sp => sp.GetRequiredService<DesktopSecretInteraction>());
        context.Services.AddSingleton<HostKeyInteraction>();
        context.Services.AddSingleton<IHostKeyInteraction>(sp => sp.GetRequiredService<HostKeyInteraction>());
        context.Services.AddLocalization(DesktopStrings.Configure);
        context.Services.AddSingleton<DesktopStrings>();
        context.Services.AddSingleton<ITransferProgressObserver, TransferNotifications>();
        context.Services.AddEventContract<TransferChanged>(new EventContractId("atomssh.transfer.changed.v1"));
    }

    public override async ValueTask OnApplicationShutdownAsync(ApplicationShutdownContext context, CancellationToken cancellationToken)
    {
        await context.Services.GetRequiredService<AtomSSH.Application.Monitoring.MonitorAppService>().DisposeAsync().ConfigureAwait(false);
        await context.Services.GetRequiredService<TransferAppService>().StopAsync(cancellationToken).ConfigureAwait(false);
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
        if (settings.Value!.MaxConcurrentTransfers < 1 || !Enum.IsDefined(settings.Value.DefaultOverwritePolicy))
            throw new DesktopStartupException("AtomSSH could not load its settings.");
        await context.Services.GetRequiredService<ITransferTaskScheduler>()
            .SetConcurrencyAsync(settings.Value.MaxConcurrentTransfers, cancellationToken).ConfigureAwait(false);
        var recovered = await context.Services.GetRequiredService<TransferAppService>().RecoverInterruptedAsync(cancellationToken).ConfigureAwait(false);
        if (!recovered.Succeeded) throw new DesktopStartupException("AtomSSH could not recover the transfer queue.");
        var progress = await context.Services.GetRequiredService<TransferAppService>().ListStateAsync(cancellationToken).ConfigureAwait(false);
        if (!progress.Succeeded) throw new DesktopStartupException("AtomSSH could not load the transfer queue.");
        context.Services.GetRequiredService<IStateRegistry>().Add(StateDefinition.Create(TransferNotifications.Statuses,
            progress.Value!.Where(row => !row.Hidden).ToImmutableDictionary(row => row.TaskId, row => row.Status), access: StateAccessPolicy.OwnerWrite,
            ownerModule: TransferNotifications.Owner));
        await context.Services.GetRequiredService<IDiagnosticLog>().WriteAsync(DiagnosticAction.Startup, null, null, cancellationToken).ConfigureAwait(false);
        var strings = context.Services.GetRequiredService<DesktopStrings>();
        strings.Theme = settings.Value.ThemeName;
        strings.CopyOnSelect = settings.Value.CopyOnSelect;
        await strings.LoadAsync(DesktopStrings.ResolveCulture(settings.Value.Language), cancellationToken).ConfigureAwait(false);
    }
}
