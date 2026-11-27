using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;

namespace AtomSSH.Infrastructure.Profiles;

public sealed class JsonSshProfileRepository : ISshProfileRepository
{
    private readonly JsonHostCatalog _store;

    public JsonSshProfileRepository(AtomSshDataDirectory directory)
    {
        _store = new JsonHostCatalog(directory);
    }

    public async Task<OperationResult<SshProfile?>> GetAsync(SshProfileId id, CancellationToken cancellationToken)
    {
        var list = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
        return !list.Succeeded
            ? OperationResult<SshProfile?>.Failure(list.Error!)
            : OperationResult<SshProfile?>.Success(list.Value!.Profiles.FirstOrDefault(profile => profile.Id == id));
    }

    public async Task<OperationResult<IReadOnlyList<SshProfile>>> ListAsync(CancellationToken cancellationToken)
    {
        var list = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
        return !list.Succeeded
            ? OperationResult<IReadOnlyList<SshProfile>>.Failure(list.Error!)
            : OperationResult<IReadOnlyList<SshProfile>>.Success(list.Value!.Profiles);
    }

    public Task<OperationResult> SaveAsync(SshProfile profile, CancellationToken cancellationToken) =>
        SaveManyAsync([profile], cancellationToken);

    public async Task<OperationResult> SaveManyAsync(IReadOnlyList<SshProfile> batch, CancellationToken cancellationToken)
    {
        foreach (var profile in batch)
        {
            var validation = ProfileValidation.Validate(profile);
            if (!validation.Succeeded) return validation;
        }

        return await _store.UpdateAsync(
            catalog =>
            {
                var byId = catalog.Profiles.ToDictionary(profile => profile.Id);
                foreach (var profile in batch)
                    byId[profile.Id] = profile.Group is { } group ? profile with { Group = catalog.ResolveGroup(group) } : profile;
                foreach (var profile in batch)
                {
                    if (profile.JumpHostProfileId is { } jump && !byId.ContainsKey(jump))
                        return OperationResult.Failure(new(SshErrorKind.Validation,
                            "SSH profile jump host was not found.", jump.Value.ToString()));
                }
                catalog.Profiles.Clear();
                catalog.Profiles.AddRange(byId.Values);
                return OperationResult.Success();
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult> DeleteAsync(SshProfileId id, CancellationToken cancellationToken)
    {
        return await _store.UpdateAsync(
            catalog =>
            {
                var users = catalog.Profiles.Where(profile => profile.JumpHostProfileId == id)
                    .Select(profile => new ProfileReference(ProfileReferenceKind.JumpHost, profile.Id.Value, profile.Name)).ToArray();
                if (users.Length != 0)
                    return OperationResult.Failure(new SshError(SshErrorKind.Validation, "SSH profile is still referenced.")
                        { DeletionReview = new(id, true, users) });
                if (catalog.Profiles.RemoveAll(profile => profile.Id == id) == 0)
                    return OperationResult.Failure(new SshError(SshErrorKind.Validation, "SSH profile no longer exists.")
                        { DeletionReview = new(id, false, []) });
                catalog.ProxyCatalog.HostBindings.Remove(id.Value);
                return OperationResult.Success();
            },
            cancellationToken).ConfigureAwait(false);
    }

}
