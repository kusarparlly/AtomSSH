using AtomSSH.Core.Hosts;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;

namespace AtomSSH.Application.Sessions;

internal sealed class HostKeyReview(IHostKeyTrustStore trust, IHostKeyInteraction? interaction = null) : IHostKeyReview
{
    public async Task<OperationResult<KnownHostEntry>> ReviewAsync(HostKeyObservation observation, CancellationToken token)
    {
        while (interaction is not null && await interaction.ConfirmAsync(observation, token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            if (observation.Comparison == HostKeyComparison.Matches)
            {
                var current = await trust.FindAsync(observation.Endpoint.Host, observation.Endpoint.Port, token).ConfigureAwait(false);
                if (!current.Succeeded) return OperationResult<KnownHostEntry>.Failure(current.Error!);
                if (current.Value == observation.Previous) return OperationResult<KnownHostEntry>.Success(current.Value!);
                observation = observation.WithCurrentTrustRecord(current.Value);
                continue;
            }

            var result = await trust.ConfirmAsync(observation, token).ConfigureAwait(false);
            if (result.Error?.HostKey is not { } revised) return result;
            observation = revised;
        }
        return OperationResult<KnownHostEntry>.Failure(new(SshErrorKind.Cancelled, "Host key confirmation was cancelled."));
    }
}
