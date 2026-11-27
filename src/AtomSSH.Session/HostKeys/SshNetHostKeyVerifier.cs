using AtomSSH.Core.Hosts;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using Renci.SshNet.Common;

namespace AtomSSH.Session.HostKeys;

internal sealed class SshNetHostKeyVerifier(IHostKeyTrustStore trustStore, IApplicationSettingsRepository? settings = null,
    IHostKeyReview? review = null)
{
    public async Task<OperationResult<Handshake>> PrepareAsync(SshEndpoint endpoint, CancellationToken cancellationToken,
        KnownHostEntry? approved = null, NetworkNodeRole nodeRole = NetworkNodeRole.Target)
    {
        var options = settings is null ? null : await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        if (options is { Succeeded: false }) return OperationResult<Handshake>.Failure(options.Error!);
        var entry = await trustStore.FindAsync(endpoint.Host, endpoint.Port, cancellationToken).ConfigureAwait(false);
        return entry.Succeeded
            ? OperationResult<Handshake>.Success(new Handshake(endpoint, entry.Value, options?.Value?.ConfirmEachSshConnection == true, approved, nodeRole))
            : OperationResult<Handshake>.Failure(entry.Error!);
    }

    public Task<OperationResult<KnownHostEntry>> ConfirmForConnectionAsync(HostKeyObservation observation, CancellationToken token) =>
        review?.ReviewAsync(observation, token) ?? Task.FromResult(OperationResult<KnownHostEntry>.Failure(
            new(SshErrorKind.Cancelled, "Host key confirmation is unavailable.")));

    internal sealed class Handshake(SshEndpoint endpoint, KnownHostEntry? previous, bool alwaysAsk, KnownHostEntry? approved, NetworkNodeRole nodeRole)
    {
        private readonly Guid _attempt = Guid.NewGuid();
        private SshError? _rejection;
        public string? Fingerprint { get; private set; }
        internal SshError? Rejection => Volatile.Read(ref _rejection);

        public void OnHostKeyReceived(object? sender, HostKeyEventArgs args)
        {
            var fingerprint = new HostKeyFingerprint("SHA256",
                Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(args.HostKey)).TrimEnd('='));
            var result = Verify(args.HostKeyName, fingerprint);
            args.CanTrust = result.Succeeded;
            if (result.Succeeded) Fingerprint = $"{fingerprint.Algorithm}:{fingerprint.Value}";
            if (!result.Succeeded)
                Volatile.Write(ref _rejection, result.Error);
        }

        internal OperationResult Verify(string keyType, HostKeyFingerprint fingerprint)
        {
            var observation = new HostKeyObservation(_attempt, endpoint, keyType, fingerprint, previous)
            {
                RequiresPerConnectionConfirmation = alwaysAsk || approved is not null,
                NodeRole = nodeRole,
                TrustRecordChangedDuringReview = approved is not null && previous != approved
            };
            if (observation.Comparison == HostKeyComparison.Matches &&
                (!observation.RequiresPerConnectionConfirmation || approved == previous))
                return OperationResult.Success();

            var message = observation.Comparison switch
            {
                HostKeyComparison.FirstSeen => "SSH host key is unknown and requires a trust decision.",
                HostKeyComparison.Changed => "SSH host key changed and connection was blocked.",
                HostKeyComparison.Matches => "Verify the server fingerprint for this connection.",
                _ => "SSH host key is not trusted."
            };
            return OperationResult.Failure(new SshError(SshErrorKind.HostKey, message,
                $"{endpoint.Host.Value}:{endpoint.Port} {keyType} {fingerprint.Algorithm}:{fingerprint.Value}")
            {
                HostKey = observation
            });
        }
    }
}
