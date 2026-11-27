namespace AtomSSH.Core.Results;

public sealed record SshError(
    SshErrorKind Kind,
    string Summary,
    string? Detail = null,
    bool IsRetryable = false,
    string? CorrelationId = null)
{
    public IReadOnlyList<AtomSSH.Core.Network.ConnectionRoute>? RouteCandidates { get; init; }
    public AtomSSH.Core.Hosts.HostKeyObservation? HostKey { get; init; }
    public bool RequiresPrivateKeyPassphrase { get; init; }
    public AtomSSH.Core.Profiles.ProfileDeletionReview? DeletionReview { get; init; }
}

public enum SshErrorKind
{
    Authentication,
    Network,
    HostKey,
    Permission,
    Path,
    PortUnavailable,
    Protocol,
    Cancelled,
    Validation,
    Configuration,
    Internal,
    DeliveryUnconfirmed
}
