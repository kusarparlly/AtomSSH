using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Network.Routes;

public class ConnectionRoutePlanner : IConnectionRoutePlanner
{
    private readonly ISshProfileRepository? _profiles;
    private readonly INetworkInventoryStore? _inventory;

    private readonly IConnectionRouteChoice? _choice;
    private readonly IProxyRepository? _proxies;

    public ConnectionRoutePlanner(ISshProfileRepository? profiles = null, INetworkInventoryStore? inventory = null, IProxyRepository? proxies = null, IConnectionRouteChoice? choice = null)
    {
        _profiles = profiles;
        _inventory = inventory;
        _proxies = proxies;
        _choice = choice;
    }

    public async Task<OperationResult<ConnectionRoute>> PlanAsync(
        ConnectionRoutePlanningRequest request,
        CancellationToken cancellationToken)
    {
        var route = await PlanHopsAsync(request, cancellationToken).ConfigureAwait(false);
        if (route.Error?.RouteCandidates is { Count: > 0 } choices && _choice is not null && !Core.Credentials.BackgroundAuthentication.IsBackground)
        {
            var selection = await _choice.ChooseAsync(choices, cancellationToken).ConfigureAwait(false);
            if (selection is null || !choices.Contains(selection)) return OperationResult<ConnectionRoute>.Failure(new(SshErrorKind.Cancelled, "Route selection cancelled."));
            route = OperationResult<ConnectionRoute>.Success(selection);
        }
        if (!route.Succeeded || _proxies is null) return route;
        var proxies = await _proxies.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (!proxies.Succeeded) return OperationResult<ConnectionRoute>.Failure(proxies.Error!);
        if (!proxies.Value!.HostBindings.TryGetValue(request.TargetProfile.Id.Value, out var id)) return route;
        var proxy = proxies.Value.Proxies.FirstOrDefault(item => item.Id == id);
        return proxy is null ? OperationResult<ConnectionRoute>.Failure(new SshError(SshErrorKind.Configuration, "Referenced proxy is missing."))
            : OperationResult<ConnectionRoute>.Success(route.Value! with { Proxy = proxy });
    }

    private async Task<OperationResult<ConnectionRoute>> PlanHopsAsync(ConnectionRoutePlanningRequest request, CancellationToken cancellationToken)
    {
        var profile = request.TargetProfile;
        if (request.PreferredJumpHostProfileId is not null)
        {
            return await CreateJumpHostRouteAsync(
                profile,
                request.PreferredJumpHostProfileId.Value,
                cancellationToken).ConfigureAwait(false);
        }

        if (profile.JumpHostProfileId is not null)
        {
            return await CreateJumpHostRouteAsync(
                profile,
                profile.JumpHostProfileId.Value,
                cancellationToken).ConfigureAwait(false);
        }

        var inventoryRoute = request.AllowInventoryFallback
            ? await TryPlanFromInventoryAsync(request, cancellationToken).ConfigureAwait(false)
            : OperationResult<ConnectionRoute?>.Success(null);
        if (!inventoryRoute.Succeeded || inventoryRoute.Value is not null)
        {
            return inventoryRoute.Succeeded
                ? OperationResult<ConnectionRoute>.Success(inventoryRoute.Value!)
                : OperationResult<ConnectionRoute>.Failure(inventoryRoute.Error!);
        }

        var route = new ConnectionRoute(
            ConnectionRouteKind.Direct,
            profile.Endpoint,
            Array.Empty<JumpHostRoute>());

        return OperationResult<ConnectionRoute>.Success(route);
    }

    private async Task<OperationResult<ConnectionRoute?>> TryPlanFromInventoryAsync(
        ConnectionRoutePlanningRequest request,
        CancellationToken cancellationToken)
    {
        if (_inventory is null)
        {
            return OperationResult<ConnectionRoute?>.Success(null);
        }

        var spaces = await _inventory.ListSpacesAsync(cancellationToken).ConfigureAwait(false);
        if (!spaces.Succeeded)
        {
            return OperationResult<ConnectionRoute?>.Failure(spaces.Error!);
        }

        var candidateSpaces = request.NetworkSpaceId is null
            ? spaces.Value!
            : spaces.Value!.Where(space => space.Id == request.NetworkSpaceId.Value).ToArray();
        var matchedRoutes = new List<ConnectionRoute>();

        foreach (var space in candidateSpaces)
        {
            var nodes = await _inventory.ListNodesAsync(space.Id, cancellationToken).ConfigureAwait(false);
            if (!nodes.Succeeded)
            {
                return OperationResult<ConnectionRoute?>.Failure(nodes.Error!);
            }

            var targetNode = nodes.Value!.FirstOrDefault(node => node.ProfileId == request.TargetProfile.Id);
            if (targetNode is null || targetNode.Role == NetworkNodeRole.JumpHost)
            {
                continue;
            }

            foreach (var jump in nodes.Value!.Where(node => node.Role == NetworkNodeRole.JumpHost && node.ProfileId is not null && node.ProfileId != request.TargetProfile.Id))
            {
                var route = await CreateJumpHostRouteAsync(request.TargetProfile, jump.ProfileId!.Value, cancellationToken).ConfigureAwait(false);
                if (!route.Succeeded) return OperationResult<ConnectionRoute?>.Failure(route.Error!);
                matchedRoutes.Add(route.Value!);
            }
        }
        return matchedRoutes.Count switch
        {
            0 => OperationResult<ConnectionRoute?>.Success(null),
            1 => OperationResult<ConnectionRoute?>.Success(matchedRoutes[0]),
            _ => OperationResult<ConnectionRoute?>.Failure(new SshError(
                SshErrorKind.Validation,
                "Connection route planning is ambiguous.",
                "Select the route for this connection.")
            { RouteCandidates = matchedRoutes })
        };
    }

    private async Task<OperationResult<ConnectionRoute>> CreateJumpHostRouteAsync(
        SshProfile profile,
        SshProfileId jumpHostProfileId,
        CancellationToken cancellationToken)
    {
        if (_profiles is null)
        {
            return OperationResult<ConnectionRoute>.Failure(new SshError(
                SshErrorKind.Configuration,
                "Jump host route planning requires an SSH profile repository."));
        }

        List<JumpHostRoute> hops = [];
        var visited = new HashSet<SshProfileId> { profile.Id };
        SshProfileId? next = jumpHostProfileId;
        while (next is { } id)
        {
            if (!visited.Add(id)) return OperationResult<ConnectionRoute>.Failure(new(SshErrorKind.Validation,
                "Jump host cycle.", string.Join(" → ", hops.Select(h => h.Endpoint.Host.Value).Append(id.Value.ToString()))));
            var jump = await _profiles.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (jump.Value is null) return OperationResult<ConnectionRoute>.Failure(jump.Error ?? new(SshErrorKind.Validation, "Jump host profile was not found.", id.Value.ToString()));
            hops.Add(new(id, jump.Value.Endpoint));
            next = jump.Value.JumpHostProfileId;
        }
        hops.Reverse();
        return OperationResult<ConnectionRoute>.Success(new(hops.Count == 1 ? ConnectionRouteKind.JumpHost : ConnectionRouteKind.ProxyJumpChain, profile.Endpoint, hops));
    }
}

public sealed class FakeConnectionRoutePlanner : ConnectionRoutePlanner
{
    public FakeConnectionRoutePlanner(ISshProfileRepository? profiles = null)
        : base(profiles)
    {
    }
}
