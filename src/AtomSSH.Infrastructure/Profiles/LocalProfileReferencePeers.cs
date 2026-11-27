using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Infrastructure.Configuration;
using static AtomSSH.Core.Profiles.ProfileReferenceErrors;

namespace AtomSSH.Infrastructure.Profiles;

// Only the process identity and empty deletion gates are shared on disk. A peer
// answers from its current runtime, including disconnects and unfinished admissions.
public sealed class LocalProfileReferencePeers(AtomSshDataDirectory directory) : IProfileReferencePeers, IDisposable
{
    private readonly string _root = Path.Combine(directory.RootPath, "profile-instances");
    private readonly Guid _id = Guid.NewGuid();
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private FileStream? _owner;
    private Task? _listener;
    private bool _disposed;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static string PipeName(Guid id) => "atomssh-profile-v1-" + id.ToString("N");
    private string Guard(SshProfileId host) => Path.Combine(_root, host.Value.ToString("N") + ".guard");
    private string Endpoint => Path.Combine(_root, _id.ToString("N") + ".peer");

    public OperationResult Listen(Func<SshProfileId[], CancellationToken, Task<OperationResult<HostProfileUse[]>>> readLocal)
    {
        lock (_gate)
        {
            if (_disposed) return OperationResult.Failure(Unavailable);
            if (_owner is not null) return _listener!.IsCompleted ? OperationResult.Failure(Unavailable) : OperationResult.Success();
            NamedPipeServerStream? server = null;
            FileStream? owner = null;
            var staging = Endpoint + ".starting";
            try
            {
                Directory.CreateDirectory(_root);
                server = new NamedPipeServerStream(PipeName(_id), PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                owner = new FileStream(staging, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Delete);
                // A visible endpoint always has an established OS lock and a listening pipe.
                File.Move(staging, Endpoint);
                _owner = owner;
                _listener = ServeAsync(server, readLocal, _stop.Token);
                return OperationResult.Success();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException)
            {
                server?.Dispose();
                owner?.Dispose();
                if (owner is not null) Remove(staging);
                return OperationResult.Failure(Unavailable);
            }
        }
    }

    public OperationResult CheckAdmission(IEnumerable<SshProfileId> hosts)
    {
        try
        {
            foreach (var host in hosts)
            {
                try { using var probe = new FileStream(Guard(host), FileMode.Open, FileAccess.Read, FileShare.Read); }
                catch (FileNotFoundException) { }
            }
            return OperationResult.Success();
        }
        catch (IOException ex) when (IsSharingConflict(ex)) { return OperationResult.Failure(Deleting); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return OperationResult.Failure(Unavailable); }
    }

    public OperationResult<IDisposable> BeginDelete(SshProfileId host)
    {
        try
        {
            Directory.CreateDirectory(_root);
            return OperationResult<IDisposable>.Success(new FileStream(Guard(host), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException ex) when (IsSharingConflict(ex)) { return OperationResult<IDisposable>.Failure(Deleting); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return OperationResult<IDisposable>.Failure(Unavailable); }
    }

    public async Task<OperationResult<HostProfileUse[]>> ReadOthersAsync(SshProfileId[] hosts, CancellationToken token)
    {
        List<HostProfileUse> uses = [];
        try
        {
            string[] files;
            try { files = Directory.GetFiles(_root, "*.peer"); }
            catch (DirectoryNotFoundException) { return OperationResult<HostProfileUse[]>.Success([]); }
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var peer)) return Failure();
                if (peer == _id || !IsAlive(file)) continue;
                try
                {
                    using var pipe = new NamedPipeClientStream(".", PipeName(peer), PipeDirection.InOut,
                        PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                    using (var connect = Deadline(token)) await pipe.ConnectAsync(connect.Token).ConfigureAwait(false);
                    using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                    foreach (var group in hosts.Chunk(byte.MaxValue))
                    {
                        using var query = Deadline(token);
                        var request = new byte[1 + 16 * group.Length];
                        request[0] = (byte)group.Length;
                        for (int i = 0; i < group.Length; i++) group[i].Value.TryWriteBytes(request.AsSpan(1 + 16 * i, 16));
                        await pipe.WriteAsync(request, query.Token).ConfigureAwait(false);
                        var line = await reader.ReadLineAsync(query.Token).ConfigureAwait(false);
                        if (line is null) throw new EndOfStreamException();
                        var rows = JsonSerializer.Deserialize<HostProfileUse[]>(line);
                        if (rows is null || rows.Any(row => row?.Reference is null || !group.Contains(row.Host) ||
                                !Enum.IsDefined(row.Reference.Kind) || row.Reference.Id == Guid.Empty)) return Failure();
                        uses.AddRange(rows);
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested && ex is IOException or OperationCanceledException or System.Net.Sockets.SocketException)
                {
                    // A process may exit between enumeration and the reply. Only the OS lock can establish that it exited.
                    if (IsAlive(file)) return Failure();
                }
            }
            return OperationResult<HostProfileUse[]>.Success(uses.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            token.ThrowIfCancellationRequested();
            return Failure();
        }
    }

    private static async Task ServeAsync(NamedPipeServerStream server,
        Func<SshProfileId[], CancellationToken, Task<OperationResult<HostProfileUse[]>>> readLocal, CancellationToken stop)
    {
        using (server)
        {
            while (!stop.IsCancellationRequested)
            {
                bool accepted = false;
                try
                {
                    await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    accepted = true;
                    using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true);
                    var count = new byte[1];
                    while (!stop.IsCancellationRequested)
                    {
                        using var query = Deadline(stop);
                        if (await server.ReadAsync(count, query.Token).ConfigureAwait(false) == 0 || count[0] == 0) break;
                        var bytes = new byte[count[0] * 16];
                        await server.ReadExactlyAsync(bytes, query.Token).ConfigureAwait(false);
                        var ids = new SshProfileId[count[0]];
                        for (int i = 0; i < ids.Length; i++) ids[i] = new(new Guid(bytes.AsSpan(i * 16, 16)));
                        var result = await readLocal(ids, query.Token).ConfigureAwait(false);
                        // Remote paths, display names and connection details stay in the owning process.
                        var reply = result.Value?.Select(row => row with { Reference = row.Reference with { Name = null } });
                        await writer.WriteLineAsync(JsonSerializer.Serialize(reply).AsMemory(), query.Token).ConfigureAwait(false);
                        await writer.FlushAsync(query.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ArgumentException or System.Net.Sockets.SocketException) { }
                finally { if (accepted) server.Disconnect(); }
            }
        }
    }

    private static CancellationTokenSource Deadline(CancellationToken token)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Timeout);
        return timeout;
    }

    private static bool IsAlive(string file)
    {
        try { using var probe = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None); }
        catch (FileNotFoundException) { return false; }
        catch (IOException ex) when (IsSharingConflict(ex)) { return true; }
        Remove(file);
        return false;
    }

    private static bool IsSharingConflict(IOException ex) => (ex.HResult & 0xffff) is 11 or 32 or 33 or 35;
    private static OperationResult<HostProfileUse[]> Failure() => OperationResult<HostProfileUse[]>.Failure(Unavailable);
    private static void Remove(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _stop.Cancel();
        }
        try { _listener?.GetAwaiter().GetResult(); }
        finally
        {
            _owner?.Dispose();
            if (_owner is not null) Remove(Endpoint);
            _stop.Dispose();
        }
    }
}
