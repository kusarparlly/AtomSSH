using System.Text.Json;
using AtomSSH.Core.Network;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Infrastructure.Configuration;
using AtomSSH.Infrastructure.Storage;

namespace AtomSSH.Infrastructure.Profiles;

internal sealed record HostCatalog(List<SshProfile> Profiles, ProxyCatalog ProxyCatalog, List<SshProfileGroup> Groups)
{
    // Old profiles and imported packages can carry the name inline, without a separate group record.
    internal SshProfileGroup ResolveGroup(SshProfileGroup group, bool migrating = false)
    {
        var existing = group.Id is { } id ? Groups.Find(g => g.Id == id) : null;
        existing ??= Groups.Find(g => string.Equals(g.Name, group.Name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        if (string.IsNullOrWhiteSpace(group.Name)) throw new JsonException("Missing host group name.");
        if (group.Id is null && migrating)
        {
            // Reads before the first v3 write must agree on the identity of a name-only group.
            var bytes = System.Text.Encoding.UTF8.GetBytes("AtomSSH:group:" + group.Name.ToUpperInvariant());
            group = group with { Id = new Guid(System.Security.Cryptography.SHA256.HashData(bytes).AsSpan(0, 16)) };
        }
        else if (group.Id is null) group = group with { Id = Guid.NewGuid() };
        Groups.Add(group);
        return group;
    }
}

// Profiles, group names and proxy bindings must change together under the same writer lock.
internal sealed class JsonHostCatalog
{
    private readonly JsonFileStore<HostCatalog> _store;
    private readonly JsonFileStore<JsonElement> _legacyProxies;
    private readonly JsonFileStore<List<SshProfileGroup>> _legacyGroups;

    public JsonHostCatalog(AtomSshDataDirectory directory)
    {
        _legacyProxies = new(Path.Combine(directory.RootPath, "proxies.json"));
        _legacyGroups = new(Path.Combine(directory.RootPath, "groups.json"));
        _store = new(directory.ProfilesFile, schemaVersion: 3, decode: DecodeAsync);
    }

    public Task<OperationResult<HostCatalog>> ReadAsync(CancellationToken token) => _store.ReadAsync(new([], new(), []), token);

    public Task<OperationResult> UpdateAsync(Func<HostCatalog, OperationResult> change, CancellationToken token) =>
        _store.UpdateAsync(new([], new(), []), catalog =>
        {
            var result = change(catalog);
            return result.Succeeded ? OperationResult<HostCatalog>.Success(catalog) : OperationResult<HostCatalog>.Failure(result.Error!);
        }, token);

    private async ValueTask<OperationResult<HostCatalog>> DecodeAsync(JsonElement? data, int version, CancellationToken token)
    {
        HostCatalog catalog;
        if (version >= 2)
        {
            if (data is not { ValueKind: JsonValueKind.Object } root ||
                !root.TryGetProperty(nameof(HostCatalog.Profiles), out var profiles) ||
                !root.TryGetProperty(nameof(HostCatalog.ProxyCatalog), out var proxies))
                throw new JsonException("Incomplete host catalog.");
            catalog = new(ReadProfiles(profiles), ReadProxies(proxies), []);
            if (version == 3)
            {
                if (!root.TryGetProperty(nameof(HostCatalog.Groups), out var groups) ||
                    groups.Deserialize<List<SshProfileGroup>>() is not { } rows)
                    throw new JsonException("Incomplete host groups.");
                foreach (var row in rows)
                {
                    if (row?.Id is null || string.IsNullOrWhiteSpace(row.Name)) throw new JsonException("Invalid host group.");
                    catalog.Groups.Add(row);
                }
                if (catalog.Groups.DistinctBy(g => g.Id).Count() != rows.Count ||
                    catalog.Groups.DistinctBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Count() != rows.Count)
                    throw new JsonException("Duplicate host group.");
            }
        }
        else
        {
            // In schema 1 (and unwrapped files), profiles are an array and bindings
            // live in proxies.json. The first successful mutation writes the combined catalog.
            var profiles = data.HasValue ? ReadProfiles(data.Value) : [];
            var legacy = await _legacyProxies.ReadAsync(default, token).ConfigureAwait(false);
            if (!legacy.Succeeded) return OperationResult<HostCatalog>.Failure(legacy.Error!);
            var proxyData = legacy.Value;
            catalog = new(profiles, proxyData.ValueKind == JsonValueKind.Undefined ? new() : ReadProxies(proxyData), []);
        }

        if (version < 3)
        {
            var groups = await _legacyGroups.ReadAsync([], token).ConfigureAwait(false);
            if (!groups.Succeeded) return OperationResult<HostCatalog>.Failure(groups.Error!);
            var inline = catalog.Profiles.Select(p => p.Group).OfType<SshProfileGroup>();
            foreach (var group in groups.Value!.Concat(inline).OrderByDescending(g => g.Id.HasValue))
                catalog.ResolveGroup(group, migrating: true);
            for (var i = 0; i < catalog.Profiles.Count; i++)
                if (catalog.Profiles[i].Group is { } group)
                    catalog.Profiles[i] = catalog.Profiles[i] with { Group = catalog.ResolveGroup(group) };
        }

        var hostIds = catalog.Profiles.Select(host => host.Id.Value).ToHashSet();
        if (hostIds.Count != catalog.Profiles.Count) throw new JsonException("Duplicate host identifiers.");
        if (version < 2)
            foreach (var orphan in catalog.ProxyCatalog.HostBindings.Keys.Except(hostIds).ToArray())
                catalog.ProxyCatalog.HostBindings.Remove(orphan);
        return OperationResult<HostCatalog>.Success(catalog);
    }

    private static List<SshProfile> ReadProfiles(JsonElement data)
    {
        var profiles = data.Deserialize<List<SshProfile>>();
        return profiles is not null && profiles.All(host => host is not null) ? profiles :
            throw new JsonException("Incomplete host list.");
    }

    private static ProxyCatalog ReadProxies(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(nameof(ProxyCatalog.Proxies), out _) ||
            !data.TryGetProperty(nameof(ProxyCatalog.HostBindings), out _))
            throw new JsonException("Incomplete proxy catalog.");
        var catalog = data.Deserialize<ProxyCatalog>();
        return catalog is { Proxies: not null, HostBindings: not null } && catalog.Proxies.All(proxy => proxy is not null)
            ? catalog : throw new JsonException("Incomplete proxy catalog.");
    }
}
