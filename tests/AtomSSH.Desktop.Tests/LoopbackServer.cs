using System.Diagnostics;

namespace AtomSSH.Desktop.Tests;

internal sealed class LoopbackServer : IDisposable
{
    public static string? Python => Environment.GetEnvironmentVariable("ATOMSSH_SSH_FIXTURE_PYTHON");
    private readonly Process _process;
    public string LoginLog { get; }
    public int Port { get; }
    public int SocksPort { get; }
    public int HttpPort { get; }

    public LoopbackServer(string workingDirectory, LoopbackServer? nextHop = null)
    {
        LoginLog = Path.Combine(workingDirectory, "logins.txt");
        var start = new ProcessStartInfo(Python!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ssh_server.py"));
        start.ArgumentList.Add(LoginLog);
        if (nextHop is not null) start.ArgumentList.Add(nextHop.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _process = Process.Start(start)!;
        try
        {
            var line = _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            var ports = line!.Split(' ').Select(int.Parse).ToArray();
            (Port, SocksPort, HttpPort) = (ports[0], ports[1], ports[2]);
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        _process.StandardInput.Close();
        if (!_process.WaitForExit(3000))
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit();
        }
        _process.Dispose();
    }
}
