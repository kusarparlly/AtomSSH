using AtomSSH.Application.Common;
using AtomSSH.Application.Profiles;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Sftp;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Sftp;

public sealed class SftpAppService
{
    private readonly ProfileReferenceCoordinator _references;
    private readonly ISshProfileRepository _profiles;
    private readonly IConnectionRoutePlanner _routePlanner;
    private readonly ISftpBrowser _browser;

    public SftpAppService(
        ISshProfileRepository profiles,
        IConnectionRoutePlanner routePlanner,
        ISftpBrowser browser, ProfileReferenceCoordinator? references = null)
    {
        _profiles = profiles;
        _routePlanner = routePlanner;
        _browser = browser;
        _references = references ?? new();
    }

    public async Task<OperationResult<ISftpDirectorySession>> OpenAsync(
        SshProfileId profileId, ConnectionRoute? selectedRoute, CancellationToken cancellationToken)
    {
        var browserId = Guid.NewGuid();
        var admission = _references.BeginUse((profileId, new ProfileReference(ProfileReferenceKind.SftpBrowser, browserId)));
        if (!admission.Succeeded) return OperationResult<ISftpDirectorySession>.Failure(admission.Error!);
        using var pending = admission.Value;
        var profile = await _profiles.GetAsync(profileId, cancellationToken).ConfigureAwait(false);
        if (!profile.Succeeded || profile.Value is null)
            return OperationResult<ISftpDirectorySession>.Failure(profile.Error ??
                ApplicationErrors.NotFound("SSH profile was not found.", profileId.Value.ToString()));

        if (selectedRoute is null)
        {
            var planned = await _routePlanner.PlanAsync(new ConnectionRoutePlanningRequest(profile.Value), cancellationToken)
                .ConfigureAwait(false);
            if (!planned.Succeeded)
                return OperationResult<ISftpDirectorySession>.Failure(planned.Error!);
            selectedRoute = planned.Value!;
        }
        else if (selectedRoute.Target != profile.Value.Endpoint)
        {
            return OperationResult<ISftpDirectorySession>.Failure(new SshError(SshErrorKind.Validation,
                "The host address changed. Open SFTP from the updated host profile."));
        }
        return await _browser.OpenAsync(profile.Value, selectedRoute, cancellationToken, browserId).ConfigureAwait(false);
    }

    public async Task<OperationResult<IReadOnlyList<SftpItem>>> ListAsync(
        SshProfileId profileId,
        RemotePath path,
        CancellationToken cancellationToken)
    {
        var pathValidation = ValidateRemotePath(path);
        if (!pathValidation.Succeeded)
        {
            return OperationResult<IReadOnlyList<SftpItem>>.Failure(pathValidation.Error!);
        }

        var opened = await OpenAsync(profileId, null, cancellationToken).ConfigureAwait(false);
        if (!opened.Succeeded) return OperationResult<IReadOnlyList<SftpItem>>.Failure(opened.Error!);
        using var session = opened.Value!;
        return await session.ListAsync(path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult> DeleteAsync(
        SshProfileId profileId,
        RemotePath path,
        CancellationToken cancellationToken)
    {
        var pathValidation = ValidateRemotePath(path);
        if (!pathValidation.Succeeded)
        {
            return pathValidation;
        }

        return await WithSessionAsync(profileId, cancellationToken,
            session => session.DeleteAsync(path, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<OperationResult> CreateDirectoryAsync(
        SshProfileId profileId,
        RemotePath path,
        CancellationToken cancellationToken)
    {
        var pathValidation = ValidateRemotePath(path);
        if (!pathValidation.Succeeded)
        {
            return pathValidation;
        }

        return await WithSessionAsync(profileId, cancellationToken,
            session => session.CreateDirectoryAsync(path, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<OperationResult> RenameAsync(
        SshProfileId profileId,
        RemotePath sourcePath,
        RemotePath targetPath,
        CancellationToken cancellationToken)
    {
        var sourceValidation = ValidateRemotePath(sourcePath);
        if (!sourceValidation.Succeeded)
        {
            return sourceValidation;
        }

        var targetValidation = ValidateRemotePath(targetPath);
        if (!targetValidation.Succeeded)
        {
            return targetValidation;
        }

        return await WithSessionAsync(profileId, cancellationToken,
            session => session.RenameAsync(sourcePath, targetPath, cancellationToken)).ConfigureAwait(false);
    }

    private async Task<OperationResult> WithSessionAsync(SshProfileId profileId, CancellationToken token,
        Func<ISftpDirectorySession, Task<OperationResult>> action)
    {
        var opened = await OpenAsync(profileId, null, token).ConfigureAwait(false);
        if (!opened.Succeeded) return OperationResult.Failure(opened.Error!);
        using var session = opened.Value!;
        return await action(session).ConfigureAwait(false);
    }

    private static OperationResult ValidateRemotePath(RemotePath path)
    {
        return string.IsNullOrWhiteSpace(path.Value)
            ? OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "Remote path is required."))
            : OperationResult.Success();
    }
}
