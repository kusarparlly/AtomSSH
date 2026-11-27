using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Infrastructure.Configuration;

namespace AtomSSH.Infrastructure.Profiles;

public sealed class JsonProfileGroups(AtomSshDataDirectory directory) : IProfileGroupRepository
{
    private readonly JsonHostCatalog _store = new(directory);

    public async Task<OperationResult<List<SshProfileGroup>>> ListAsync(CancellationToken token)
    {
        var read = await _store.ReadAsync(token).ConfigureAwait(false);
        return read.Succeeded ? OperationResult<List<SshProfileGroup>>.Success(read.Value!.Groups.OrderBy(g => g.Name).ToList())
            : OperationResult<List<SshProfileGroup>>.Failure(read.Error!);
    }

    public Task<OperationResult> SaveAsync(SshProfileGroup group, CancellationToken token) => _store.UpdateAsync(catalog =>
    {
        var existing = group.Id is { } id ? catalog.Groups.Find(g => g.Id == id) : null;
        return SaveName(catalog, existing, group with { Name = group.Name.Trim(), Id = group.Id ?? Guid.NewGuid() });
    }, token);

    public Task<OperationResult> RenameAsync(SshProfileGroup expected, string name, CancellationToken token) =>
        _store.UpdateAsync(catalog => catalog.Groups.Contains(expected)
            ? SaveName(catalog, expected, expected with { Name = name.Trim() })
            : Changed(), token);

    private static OperationResult SaveName(HostCatalog catalog, SshProfileGroup? existing, SshProfileGroup updated)
    {
        if (string.IsNullOrWhiteSpace(updated.Name) || catalog.Groups.Any(g => g.Id != updated.Id &&
                string.Equals(g.Name, updated.Name, StringComparison.OrdinalIgnoreCase)))
            return OperationResult.Failure(new(SshErrorKind.Validation, "Enter a unique group name.", "GroupNameUnavailable"));
        if (existing is null) catalog.Groups.Add(updated);
        else
        {
            catalog.Groups[catalog.Groups.IndexOf(existing)] = updated;
            for (var i = 0; i < catalog.Profiles.Count; i++)
                if (catalog.Profiles[i].Group?.Id == existing.Id)
                    catalog.Profiles[i] = catalog.Profiles[i] with { Group = updated };
        }
        return OperationResult.Success();
    }

    public Task<OperationResult> RemoveAsync(SshProfileGroup group, CancellationToken token) => _store.UpdateAsync(catalog =>
    {
        if (!catalog.Groups.Contains(group)) return Changed();
        if (catalog.Profiles.Any(p => p.Group?.Id == group.Id))
            return OperationResult.Failure(new(SshErrorKind.Validation, "Move the hosts out of this group first.", "GroupHasHosts"));
        catalog.Groups.Remove(group);
        return OperationResult.Success();
    }, token);

    private static OperationResult Changed() =>
        OperationResult.Failure(new(SshErrorKind.Validation, "This group has changed. Reopen its menu.", "GroupChanged"));
}
