using AtomUI.City.Core.Threading;
using AtomUI.City.Presentation;
using AtomUI.City.Routing;
using Avalonia.Controls;

namespace AtomSSH.Desktop.Hosts;

public partial class HostLibraryWindow
{
    private sealed class WorkspacePage(Control view, string titleResourceKey, string sidebarItem)
    {
        internal Control View { get; } = view;
        internal WorkspacePageViewModel Model { get; } = new(titleResourceKey, sidebarItem);
    }

    private sealed class PagePlan(RouteReference route, WorkspacePage page, BoundViewHandle? existing,
        IUiDispatcher dispatcher, Func<Task<bool>>? prepare) : IRoutePresentationPlanFactory
    {
        public async ValueTask<RouteOutletCommitPlan> CreateAsync(RoutePresentationPlanContext context, CancellationToken cancellationToken)
        {
            if (context.Navigation.Route.RouteId != route.Id)
                throw new InvalidOperationException("The requested page does not match the committed route.");
            if (prepare is not null)
                await dispatcher.PostAsync(async _ =>
                {
                    if (!await prepare()) throw new InvalidDataException("Workspace page data could not be loaded.");
                }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return RouteOutletCommitPlan.Replace(context.OutletName, existing ?? BoundViewHandle.FromExisting(page.View, page.Model), routeId: route.Id);
        }
    }

    private IRouter _router = null!;
    private WindowSession _windowSession = null!;
    private IRouteOutlet _outlet = null!;
    private IRoutePresentationCoordinator _coordinator = null!;
    private IUiDispatcher _pageDispatcher = null!;
    private Dictionary<RouteReference, WorkspacePage> _pages = null!;
    private WorkspacePage? _currentPage;
    // Include shell selection, drawer state and docking in the order of the page commits.
    private readonly SemaphoreSlim _windowNavigation = new(1);

    internal void BindNavigation(WindowSession session, IRouter router, IRoutePresentationCoordinator coordinator, IUiDispatcher dispatcher)
    {
        _router = router;
        _windowSession = session;
        _coordinator = coordinator;
        _pageDispatcher = dispatcher;
        _pages = new()
        {
            [WorkspaceRoutes.Hosts()] = new(LibraryPane, "Hosts", "NavHosts"),
            [WorkspaceRoutes.Workbench()] = new(Workbench, "Workbench", "Workbench"),
            [WorkspaceRoutes.Monitoring()] = new(MonitorDashboard, "Monitoring", "Monitoring"),
            [WorkspaceRoutes.Keychain()] = new(KeychainPane, "Keychain", "Keychain"),
            [WorkspaceRoutes.Network()] = new(NetworkRoutes, "NetworkPage", "NavProxy"),
            [WorkspaceRoutes.Forwards()] = new(ForwardPage, "Forwards", "Forwards"),
            [WorkspaceRoutes.Settings()] = new(TransferPreferences, "Settings", "Settings"),
            [WorkspaceRoutes.Transfers()] = new(QueuePage, "Transfers", "Workbench"),
            [WorkspaceRoutes.Snippets()] = new(SnippetLibrary, "Snippets", "Workbench"),
            [WorkspaceRoutes.Import()] = new(ImportFiles, "ImportExport", "NavHosts")
        };
        foreach (var page in _pages.Values)
        {
            page.View.IsVisible = false;
            MainPane.Children.Remove(page.View);
        }
        session.RegisterOutlet("primary", new AvaloniaRouteOutletTarget(PageOutlet));
        _outlet = session.GetOutlet("primary");
        Opened += OpenInitialPage;
    }

    private async void OpenInitialPage(object? sender, EventArgs e)
    {
        Opened -= OpenInitialPage;
        await ShowHostsAsync();
    }

    private async Task<bool> NavigateAsync(RouteReference route, Func<Task<bool>>? prepare = null)
    {
        try { await _windowNavigation.WaitAsync(_windowToken); }
        catch (OperationCanceledException) when (_windowToken.IsCancellationRequested) { return false; }
        try
        {
            var page = _pages[route];
            var result = await _coordinator.NavigateAsync(_router, _outlet,
                token => _router.NavigateAsync(route, new NavigationOptions { ForceReload = true }, token),
                new PagePlan(route, page, page == _currentPage ? _outlet.CurrentEntry?.Handle : null, _pageDispatcher, prepare), _windowToken);
            if (_windowToken.IsCancellationRequested) return false;
            if (!result.Succeeded)
            {
                if (_currentPage is not null) SelectSidebarItem(_currentPage.Model.SidebarItem);
                StatusText.Text = TextFor("LoadError");
                this.ShowMessage(StatusText.Text, AtomUI.Desktop.Controls.MessageType.Error);
                return false;
            }

            ReleaseRuleSidebar();
            if (_currentPage is { } previous)
            {
                if (previous.View == KeychainPane) Vault.CloseDrawer();
                previous.View.IsVisible = false;
            }
            _currentPage = page;
            page.View.IsVisible = true;
            SelectSidebarItem(page.Model.SidebarItem);
            SyncWorkspace();
            PasswordInput.Text = null;
            SetDrawer(null);
            StatusText.Text = TextFor(page.Model.TitleResourceKey);
            BackgroundQueue.IsVisible = false;
            return true;
        }
        finally { _windowNavigation.Release(); }
    }
}
