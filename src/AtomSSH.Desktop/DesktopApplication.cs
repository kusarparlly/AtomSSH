using AtomUI.Controls;
using System.Globalization;
using AtomUI;
using AtomSSH.Desktop.Hosts;
using AtomSSH.Desktop.Localization;
using AtomSSH.Application.Sessions;
using AtomSSH.Application.Sftp;
using AtomSSH.Application.Transfers;
using AtomSSH.Application.Settings;
using AtomSSH.Desktop.Transfers;
using AtomSSH.Core.Ports;
using AtomUI.City.EventBus;
using Avalonia.Threading;
using AtomUI.City.Core.Hosting;
using AtomUI.City.Presentation;
using AtomUI.City.Core.Threading;
using AtomUI.City.Routing;
using AtomUI.Desktop.Controls;
using AtomUI.Theme;
using AtomUI.Theme.Language;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Desktop;

internal sealed class DesktopApplication(IApplicationHost host) : Avalonia.Application
{
    public override void Initialize()
    {
        Name = "AtomSSH";
        var strings = host.Services.GetRequiredService<DesktopStrings>();
        foreach (var (key, value) in strings.Values) Resources[key] = value;
        this.UseAtomUI(builder =>
        {
            builder.WithDefaultLanguageVariant(strings.Culture == "zh-CN"
                ? LanguageVariant.zh_CN : LanguageVariant.en_US);
            builder.UseDesktopControls();
        });
    }

    internal void ApplyPreferences(DesktopStrings strings)
    {
        foreach (var (key, value) in strings.Values) Resources[key] = value;
        var manager = this.GetThemeManager()!;
        manager.LanguageVariant = strings.Culture == "zh-CN" ? LanguageVariant.zh_CN : LanguageVariant.en_US;
        manager.IsDarkThemeMode = strings.Theme switch
        {
            "Dark" => true,
            "Light" => false,
            _ => PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark
        };
        ApplyPalette();
    }

    private void ApplyPalette()
    {
        bool dark = this.GetThemeManager()!.IsDarkThemeMode;
        Resources["SecondaryText"] = Avalonia.Media.Brush.Parse(dark ? "#B4C3D9" : "#52657F");
        Resources["SelectedSurface"] = Avalonia.Media.Brush.Parse(dark ? "#233D62" : "#EAF1FE");
        Resources["SelectedInk"] = Avalonia.Media.Brush.Parse(dark ? "#92BDFF" : "#205CBD");
        Resources["PageBackground"] = Avalonia.Media.Brush.Parse(dark ? "#17202D" : "#FFFFFF");
        Resources["HostListHeaderBackground"] = Avalonia.Media.Brush.Parse(dark ? "#1D2836" : "#F7F8FA");
        Resources["SubtleSurface"] = dark ? Resources["PageBackground"] : Avalonia.Media.Brush.Parse("#F5F7FB");
        Resources["PaneBackground"] = Avalonia.Media.Brush.Parse(dark ? "#222E40" : "#FFFFFF");
        Resources["PaneOutline"] = Avalonia.Media.Brush.Parse(dark ? "#48566B" : "#E1E7EF");
        Resources["TitleBarDivider"] = dark ? Resources["PaneOutline"] : Avalonia.Media.Brush.Parse("#E6E8EB");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var strings = host.Services.GetRequiredService<DesktopStrings>();
        ApplyPreferences(strings);
        if (PlatformSettings is { } platform)
            platform.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(() => ApplyPreferences(strings));
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = CreateMainWindow(host, desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    internal static HostLibraryWindow CreateMainWindow(IApplicationHost host, IClassicDesktopStyleApplicationLifetime desktop)
    {
        var runtime = host.Services.GetRequiredService<IPresentationRuntime>();
        runtime.Attach(desktop, host.HostScope);
        var window = new HostLibraryWindow();
        var session = runtime.RegisterWindow(window, "main");
        host.Services.GetRequiredService<HostKeyInteraction>().Attach(window, session.Scope.CancellationToken);
        var services = host.Services.CreateAsyncScope();
        window.Closed += (_, _) => window.WindowCleanup = ReleaseWindowAsync();
        async Task ReleaseWindowAsync()
        {
            try { await window.CloseWorkspaceAsync(); }
            finally { await services.DisposeAsync(); }
        }
        window.BindLibrary(services.ServiceProvider.GetRequiredService<HostLibraryViewModel>(),
            services.ServiceProvider.GetRequiredService<SessionAppService>(),
            services.ServiceProvider.GetRequiredService<WorkspaceOpenService>(),
            services.ServiceProvider.GetRequiredService<SftpAppService>(),
            services.ServiceProvider.GetRequiredService<TransferAppService>(),
            services.ServiceProvider.GetRequiredService<SettingsAppService>(),
            services.ServiceProvider.GetRequiredService<AtomSSH.Application.PortForwarding.PortForwardAppService>(),
            services.ServiceProvider.GetRequiredService<AtomSSH.Application.Network.ProxyAppService>(),
            services.ServiceProvider.GetRequiredService<AtomSSH.Application.Monitoring.MonitorAppService>(),
            services.ServiceProvider.GetRequiredService<IHostKeyReview>(),
            session.Scope.CancellationToken);
        var vault = services.ServiceProvider.GetRequiredService<IVaultAccess>();
        services.ServiceProvider.GetRequiredService<DesktopSecretInteraction>().Attach(window, vault);
        window.Vault.TrustCatalog = services.ServiceProvider.GetRequiredService<AtomSSH.Core.Hosts.IKnownHostCatalog>();
        window.VaultAccess = vault;
        window.ImportFiles.ApplySettings = window.TransferPreferences.ApplyImportedAsync;
        window.ImportFiles.PackageReviewer = services.ServiceProvider.GetRequiredService<AtomSSH.Application.ImportExport.PackageReview>();
        window.ImportFiles.Bind(services.ServiceProvider.GetRequiredService<AtomSSH.Core.ImportExport.IOpenSshReader>(),
            services.ServiceProvider.GetRequiredService<IHostKeyTrustStore>(), services.ServiceProvider.GetRequiredService<AtomSSH.Application.ImportExport.ImportExportAppService>(),
            services.ServiceProvider.GetRequiredService<HostLibraryViewModel>(), session.Scope.CancellationToken);
        var transferState = services.ServiceProvider.GetRequiredService<AtomUI.City.State.IApplicationState>().Get(TransferNotifications.Statuses);
        window.TransferStatusFor = id => transferState.Value.TryGetValue(id, out var state) ? state : null;
        window.NetworkInventory = services.ServiceProvider.GetRequiredService<AtomSSH.Application.Network.NetworkInventoryAppService>();
        window.NetworkRoutes.InventoryService = window.NetworkInventory;
        window.SnippetLibrary.Bind(services.ServiceProvider.GetRequiredService<AtomSSH.Application.CommandSnippets.CommandSnippetAppService>(), session.Scope.CancellationToken);
        window.Vault.Bind(window, vault, services.ServiceProvider.GetRequiredService<AtomSSH.Core.Credentials.IPrivateKeyInspector>(),
            services.ServiceProvider.GetRequiredService<AtomSSH.Application.Credentials.CredentialAppService>(),
            services.ServiceProvider.GetRequiredService<HostLibraryViewModel>(), services.ServiceProvider.GetRequiredService<SettingsAppService>(), session.Scope.CancellationToken);
        var preferences = services.ServiceProvider.GetRequiredService<DesktopStrings>();
        window.CopySelectionEnabled = () => preferences.CopyOnSelect;
        window.TransferPreferences.BindAppearance(preferences, services.ServiceProvider.GetRequiredService<AtomSSH.Infrastructure.Configuration.AtomSshDataDirectory>());
        window.BindNavigation(session, services.ServiceProvider.GetRequiredService<IRouter>(),
            services.ServiceProvider.GetRequiredService<IRoutePresentationCoordinator>(), services.ServiceProvider.GetRequiredService<IUiDispatcher>());
        var tray = new Avalonia.Controls.TrayIcon { Icon = window.Icon, ToolTipText = "AtomSSH", IsVisible = true };
        void Restore() { window.Show(); window.WindowState = Avalonia.Controls.WindowState.Normal; window.Activate(); }
        tray.Clicked += (_, _) => Restore();
        var menu = new Avalonia.Controls.NativeMenu();
        var restore = new Avalonia.Controls.NativeMenuItem("AtomSSH");
        restore.Click += (_, _) => Restore();
        menu.Add(restore);
        tray.Menu = menu;
        window.Closed += (_, _) => tray.Dispose();
        window.TransferPreferences.TrayButton.Click += (_, _) => window.Hide();
        services.ServiceProvider.GetRequiredService<IEventSubscriber>().Subscribe<TransferChanged>(session.Scope, (_, _) =>
        {
            Dispatcher.UIThread.Post(window.TransferQueue.NotifyChange);
            return ValueTask.CompletedTask;
        });
        return window;
    }
}
