using AtomSSH.Core.Hosts;
using AtomSSH.Core.Network;

namespace AtomSSH.Desktop;

internal static class HostKeyPrompt
{
    public static (string Heading, string Detail) Describe(HostKeyObservation observation)
    {
        static string TextFor(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
        var heading = observation.Comparison switch
        {
            HostKeyComparison.Changed => "ChangedFingerprint",
            HostKeyComparison.Matches => "ConfirmFingerprint",
            HostKeyComparison.FirstSeen => "FirstFingerprint",
            _ => "RejectedFingerprint"
        };
        var previous = observation.Previous;
        var fingerprint = observation.Fingerprint;
        var node = observation.NodeRole switch
        {
            NetworkNodeRole.JumpHost => TextFor("JumpHost") + " · ",
            NetworkNodeRole.Target => TextFor("TargetHost") + " · ",
            _ => ""
        };
        var detail = $"{node}{observation.Endpoint.Host.Value}:{observation.Endpoint.Port}\n" +
            $"{TextFor("NewFingerprint")} · {observation.KeyType} {fingerprint.Algorithm}:{fingerprint.Value}" +
            (previous is null ? "" : $"\n{TextFor("OldFingerprint")} · {previous.KeyType} {previous.Fingerprint.Algorithm}:{previous.Fingerprint.Value}");
        if (observation.TrustRecordChangedDuringReview) detail = TextFor("TrustRecordChanged") + "\n" + detail;
        return (TextFor(heading), detail);
    }
}
