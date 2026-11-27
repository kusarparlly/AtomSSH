using AtomSSH.Core.Transfers;
using AtomSSH.Infrastructure.Configuration;

namespace AtomSSH.Infrastructure.Transfers;

// An OS handle distinguishes a crashed executor from an active second AtomSSH process.
public sealed class TransferExecutionOwner(AtomSshDataDirectory directory) : ITransferExecutionOwner, IDisposable
{
    private readonly Guid _id = Guid.NewGuid();
    private readonly object _gate = new();
    private FileStream? _lease;
    private string FileFor(Guid id) => Path.Combine(directory.RootPath, "transfer-owners", id.ToString("N") + ".lock");
    public Guid Id
    {
        get
        {
            lock (_gate)
            {
                if (_lease is null)
                {
                    var path = FileFor(_id);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    _lease = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                }
                return _id;
            }
        }
    }
    public bool IsAlive(Guid owner)
    {
        var path = FileFor(owner);
        try
        {
            using var handle = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }
    public void Dispose()
    {
        lock (_gate)
        {
            if (_lease is null) return;
            _lease.Dispose(); _lease = null;
            try { File.Delete(FileFor(_id)); } catch (IOException) { }
        }
    }
}
