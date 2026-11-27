using AtomSSH.Core.ValueObjects;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Network;

namespace AtomSSH.Core.Hosts;

public sealed record KnownHostEntry(
    HostName Host,
    int Port,
    string KeyType,
    HostKeyFingerprint Fingerprint,
    DateTimeOffset FirstTrustedAt,
    DateTimeOffset LastSeenAt,
    HostKeyTrustDecision Decision);

public sealed record HostKeyFingerprint(string Algorithm, string Value);

public sealed record HostKeyObservation(
    Guid AttemptId,
    SshEndpoint Endpoint,
    string KeyType,
    HostKeyFingerprint Fingerprint,
    KnownHostEntry? Previous)
{
    public bool RequiresPerConnectionConfirmation { get; init; }
    public NetworkNodeRole? NodeRole { get; init; }
    public bool TrustRecordChangedDuringReview { get; init; }
    public HostKeyObservation WithCurrentTrustRecord(KnownHostEntry? current) =>
        this with { Previous = current, TrustRecordChangedDuringReview = true };
    public HostKeyComparison Comparison => Previous switch
    {
        null => HostKeyComparison.FirstSeen,
        { Decision: not HostKeyTrustDecision.Trusted } => HostKeyComparison.Rejected,
        _ when Previous.KeyType == KeyType && Previous.Fingerprint == Fingerprint => HostKeyComparison.Matches,
        _ => HostKeyComparison.Changed
    };
}

public enum HostKeyComparison { FirstSeen, Matches, Changed, Rejected }

public enum HostKeyTrustDecision
{
    Unknown,
    Trusted,
    Rejected,
    Changed
}
