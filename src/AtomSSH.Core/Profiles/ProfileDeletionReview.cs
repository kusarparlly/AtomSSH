using AtomSSH.Core.ValueObjects;
using AtomSSH.Core.Results;

namespace AtomSSH.Core.Profiles;

public enum ProfileReferenceKind
{
    JumpHost, NetworkNode, MonitorPanel, SshSession, SftpBrowser, ForwardRule, ForwardInstance,
    Upload, Download, CopySource, CopyTarget
}

public sealed record ProfileReference(ProfileReferenceKind Kind, Guid Id, string? Name = null);

public sealed record HostProfileUse(SshProfileId Host, ProfileReference Reference);

public static class ProfileReferenceErrors
{
    public static SshError Deleting { get; } = new(SshErrorKind.Validation,
        "Host deletion is in progress. Refresh and try again.", IsRetryable: true);
    public static SshError Unavailable { get; } = new(SshErrorKind.Configuration,
        "Could not verify host references in another AtomSSH instance. Try again.", IsRetryable: true);
}

/// <summary>Coordinate instances using one data directory. Live references belong to the originating instance.</summary>
public interface IProfileReferencePeers
{
    OperationResult Listen(Func<SshProfileId[], CancellationToken, Task<OperationResult<HostProfileUse[]>>> readLocal);
    OperationResult CheckAdmission(IEnumerable<SshProfileId> hosts);
    OperationResult<IDisposable> BeginDelete(SshProfileId host);
    Task<OperationResult<HostProfileUse[]>> ReadOthersAsync(SshProfileId[] hosts, CancellationToken token);
}

public sealed record ProfileDeletionReview(SshProfileId Id, bool Exists, IReadOnlyList<ProfileReference> References)
{
    public bool CanDelete => Exists && References.Count == 0;
}
