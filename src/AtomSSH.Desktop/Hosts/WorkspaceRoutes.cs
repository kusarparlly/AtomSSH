using AtomUI.City.Routing;
using AtomUI.City.Mvvm;

namespace AtomSSH.Desktop.Hosts;

public sealed class WorkspacePageViewModel(string titleResourceKey, string sidebarItem) : ViewModelBase
{
    public string TitleResourceKey { get; } = titleResourceKey;
    public string SidebarItem { get; } = sidebarItem;
}

[RouteMap]
public static partial class WorkspaceRoutes
{
    [Route("hosts", typeof(WorkspacePageViewModel), Id = "hosts")]
    public static partial RouteReference Hosts();

    [Route("workbench", typeof(WorkspacePageViewModel), Id = "workbench")]
    public static partial RouteReference Workbench();

    [Route("monitoring", typeof(WorkspacePageViewModel), Id = "monitoring")]
    public static partial RouteReference Monitoring();

    [Route("keychain", typeof(WorkspacePageViewModel), Id = "keychain")]
    public static partial RouteReference Keychain();

    [Route("network", typeof(WorkspacePageViewModel), Id = "network")]
    public static partial RouteReference Network();

    [Route("forwards", typeof(WorkspacePageViewModel), Id = "forwards")]
    public static partial RouteReference Forwards();

    [Route("settings", typeof(WorkspacePageViewModel), Id = "settings")]
    public static partial RouteReference Settings();

    [Route("transfers", typeof(WorkspacePageViewModel), Id = "transfers")]
    public static partial RouteReference Transfers();

    [Route("snippets", typeof(WorkspacePageViewModel), Id = "snippets")]
    public static partial RouteReference Snippets();

    [Route("import", typeof(WorkspacePageViewModel), Id = "import")]
    public static partial RouteReference Import();
}
