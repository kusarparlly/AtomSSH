using System.Globalization;
using AtomSSH.Core.Monitoring;
using AtomSSH.Core.Network;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Session.Errors;
using Renci.SshNet;

namespace AtomSSH.Session.Connections;

internal sealed class LinuxMonitorSource(SshNetClientConnector connector, SshNetSessionRuntime sessions) : ILinuxMonitorSource
{
    public string CollectionCommand => Monitor.ReadMetrics;
    public async Task<OperationResult<ILinuxMonitorSession>> OpenAsync(SshProfile host, ConnectionRoute route, CancellationToken token)
    {
        var online = await sessions.ListSnapshotsAsync(token).ConfigureAwait(false);
        foreach (var row in online.Value!.Where(row => row.ProfileId == host.Id && row.State == Core.Terminal.SshSessionState.Connected))
        {
            var lease = sessions.AcquireConnection(row.Id, host.Id, out var client);
            if (lease is not null && client is not null) return OperationResult<ILinuxMonitorSession>.Success(new Monitor(client, lease));
        }
        var connected = await connector.ConnectSshClientAsync(host, route, token).ConfigureAwait(false);
        return connected.Succeeded ? OperationResult<ILinuxMonitorSession>.Success(new Monitor(connected.Value!.Client, connected.Value))
            : OperationResult<ILinuxMonitorSession>.Failure(connected.Error!);
    }

    private sealed class Monitor(SshClient client, IDisposable owner) : ILinuxMonitorSession
    {
        // Fixed read-only commands. No host, panel or mount name is interpolated into the remote shell.
        internal const string ReadMetrics = """
            export LC_ALL=C
            test -r /proc/stat || exit 1
            head -n1 /proc/stat
            awk '{print "load",$1,$2,$3}' /proc/loadavg
            awk '/^MemTotal:|^MemAvailable:/{print $1,$2}' /proc/meminfo
            df -P -k | awk 'NR>1 && $5 ~ /%$/ {pct=$5; $1=$2=$3=$4=$5=""; sub(/^ +/,""); print "disk",pct,$0}'
            awk 'NR>2 && $1 != "lo:" {rx+=$2; tx+=$10} END {print "net",rx+0,tx+0}' /proc/net/dev
            """;
        private double _total, _idle, _rx, _tx;
        private DateTimeOffset? _last;
        public async Task<HostSample> SampleAsync(CancellationToken token)
        {
            var now = DateTimeOffset.UtcNow;
            try
            {
                using var cmd = client.CreateCommand(ReadMetrics);
                cmd.CommandTimeout = TimeSpan.FromSeconds(8);
                await cmd.ExecuteAsync(token).ConfigureAwait(false);
                if (cmd.ExitStatus != 0) return new(now, new Dictionary<string, double>(), new(SshErrorKind.Protocol, "Linux metrics unavailable."));
                var metrics = new Dictionary<string, double>();
                double mem = 0, available = -1;
                foreach (var line in cmd.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2) continue;
                    static double Number(string s) => double.Parse(s.TrimEnd('%'), CultureInfo.InvariantCulture);
                    switch (parts[0])
                    {
                        case "cpu" when parts.Length >= 6:
                            var total = parts.Skip(1).Take(8).Sum(Number);
                            var idle = Number(parts[4]) + Number(parts[5]);
                            if (_last.HasValue && total > _total) metrics["CPU %"] = Math.Clamp(100 * (1 - (idle - _idle) / (total - _total)), 0, 100);
                            _total = total; _idle = idle;
                            break;
                        case "load" when parts.Length >= 4:
                            metrics["Load 1m"] = Number(parts[1]); metrics["Load 5m"] = Number(parts[2]); metrics["Load 15m"] = Number(parts[3]); break;
                        case "MemTotal:": mem = Number(parts[1]); break;
                        case "MemAvailable:": available = Number(parts[1]); break;
                        case "disk" when parts.Length >= 3: metrics["Disk % " + string.Join(' ', parts.Skip(2))] = Number(parts[1]); break;
                        case "net" when parts.Length == 3:
                            var rx = Number(parts[1]); var tx = Number(parts[2]);
                            if (_last is { } last && now > last && rx >= _rx && tx >= _tx)
                            {
                                metrics["RX B/s"] = (rx - _rx) / (now - last).TotalSeconds;
                                metrics["TX B/s"] = (tx - _tx) / (now - last).TotalSeconds;
                            }
                            _rx = rx; _tx = tx;
                            break;
                    }
                }
                if (mem > 0 && available >= 0)
                {
                    metrics["RAM %"] = Math.Clamp(100 * (1 - available / mem), 0, 100);
                    metrics["RAM MiB"] = (mem - available) / 1024; metrics["RAM total MiB"] = mem / 1024;
                }
                _last = now;
                return new(now, metrics);
            }
            catch (Exception ex) when (!token.IsCancellationRequested) { return new(now, new Dictionary<string, double>(), SshNetErrorMapper.Map(ex)); }
        }
        public void Dispose() => owner.Dispose();
    }
}
