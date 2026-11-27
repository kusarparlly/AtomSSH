using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using AtomSSH.Core.Ports;
using AtomSSH.Infrastructure.CommandSnippets;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Credentials;
using AtomSSH.Infrastructure.HostKeys;
using AtomSSH.Infrastructure.ImportExport;
using AtomSSH.Infrastructure.NetworkInventory;
using AtomSSH.Infrastructure.PortForwarding;
using AtomSSH.Infrastructure.Profiles;
using AtomSSH.Infrastructure.Transfers;

namespace AtomSSH.Infrastructure.DependencyInjection;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddAtomSSHInfrastructure(this IServiceCollection services)
    {
        services.TryAddSingleton(AtomSshDataDirectory.CreateDefault());
        services.AddSingleton<AtomSSH.Core.Terminal.IConnectionHistory, JsonConnectionHistory>();
        services.AddSingleton<AtomSSH.Core.Profiles.IProfileGroupRepository, JsonProfileGroups>();
        services.AddSingleton<ISshProfileRepository, JsonSshProfileRepository>();
        services.AddSingleton<AtomSSH.Core.Profiles.IProfileReferencePeers, LocalProfileReferencePeers>();
        services.AddSingleton<IDiagnosticLog, LocalDiagnosticLog>();
        services.AddSingleton<IApplicationSettingsRepository, JsonApplicationSettingsRepository>();
        services.AddSingleton<JsonHostKeyTrustStore>();
        services.AddSingleton<IHostKeyTrustStore>(sp => sp.GetRequiredService<JsonHostKeyTrustStore>());
        services.AddSingleton<AtomSSH.Core.Hosts.IKnownHostCatalog>(sp => sp.GetRequiredService<JsonHostKeyTrustStore>());
        services.AddSingleton<ITransferTaskStore, JsonTransferTaskStore>();
        services.AddSingleton<AtomSSH.Core.Transfers.ITransferExecutionOwner, TransferExecutionOwner>();
        services.AddSingleton<ITransferStateStore, JsonTransferStateStore>();
        services.AddSingleton<AtomSSH.Core.Monitoring.IMonitorPanelStore, AtomSSH.Infrastructure.Monitoring.JsonMonitorPanelStore>();
        services.AddSingleton<AtomSSH.Core.Network.IProxyRepository, JsonProxyRepository>();
        services.AddSingleton<INetworkInventoryStore, JsonNetworkInventoryStore>();
        services.AddSingleton<ICommandSnippetRepository, JsonCommandSnippetRepository>();
        services.AddSingleton<IPortForwardProfileRepository, JsonPortForwardProfileRepository>();
        services.AddSingleton<LocalCredentialStore>();
        services.AddSingleton<AtomSSH.Core.Credentials.IPrivateKeyPassphraseStore>(sp => sp.GetRequiredService<LocalCredentialStore>());
        services.AddSingleton<IVaultAccess>(sp => sp.GetRequiredService<LocalCredentialStore>());
        services.AddSingleton<ICredentialStore>(provider => provider.GetRequiredService<LocalCredentialStore>());
        services.AddSingleton<ICredentialResolver>(provider => provider.GetRequiredService<LocalCredentialStore>());
        services.AddSingleton<AtomSSH.Core.ImportExport.IOpenSshReader, OpenSshReader>();
        services.AddSingleton<IImportExportService, LocalImportExportService>();

        return services;
    }
}
