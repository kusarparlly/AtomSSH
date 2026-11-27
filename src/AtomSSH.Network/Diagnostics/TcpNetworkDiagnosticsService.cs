using System.Diagnostics;
using System.Net.Sockets;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;

namespace AtomSSH.Network.Diagnostics;

public sealed class TcpNetworkDiagnosticsService : INetworkDiagnosticsService
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    public async Task<OperationResult<NetworkDiagnosticResult>> DiagnoseAsync(
        ConnectionRoute route,
        CancellationToken cancellationToken)
    {
        var stage = route.Proxy is not null ? "ProxyEntry" : route.JumpHosts.Count > 0 ? "JumpEntry" : "TargetEndpoint";
        var endpoint = route.Proxy is { } proxy ? new SshEndpoint(new(proxy.Host), proxy.Port) : route.JumpHosts.FirstOrDefault()?.Endpoint ?? route.Target;
        var start = Stopwatch.GetTimestamp();
        var error = await CheckEndpointAsync(endpoint, "TCP endpoint is not reachable.", cancellationToken).ConfigureAwait(false);
        var sample = new EndpointObservation(stage, endpoint, DateTimeOffset.UtcNow, Stopwatch.GetElapsedTime(start), error);
        return OperationResult<NetworkDiagnosticResult>.Success(new(route, error is null ? [] : [error], sample));
    }

    private static async Task<SshError?> CheckEndpointAsync(
        SshEndpoint endpoint,
        string summary,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(DefaultTimeout);

            using var client = new TcpClient();
            await client.ConnectAsync(endpoint.Host.Value, endpoint.Port, timeoutSource.Token)
                .ConfigureAwait(false);

            return null;
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new SshError(
                SshErrorKind.Network,
                summary,
                $"{endpoint.Host.Value}:{endpoint.Port} timed out after {DefaultTimeout.TotalSeconds:0.#}s. {exception.Message}",
                IsRetryable: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            return new SshError(
                SshErrorKind.Network,
                summary,
                SshErrorRedactor.RedactDetail($"{endpoint.Host.Value}:{endpoint.Port} failed after {stopwatch.ElapsedMilliseconds}ms. {exception.Message}"),
                IsRetryable: true);
        }
    }
}
