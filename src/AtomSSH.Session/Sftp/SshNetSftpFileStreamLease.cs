using AtomSSH.Core.Ports;
using AtomSSH.Session.Connections;
using Renci.SshNet;

namespace AtomSSH.Session.Sftp;

internal sealed class SshNetSftpFileStreamLease : ISftpFileStreamLease
{
    private readonly SshNetClientConnection<SftpClient> _connection;

    public SshNetSftpFileStreamLease(
        SshNetClientConnection<SftpClient> connection,
        Stream stream,
        long? length)
    {
        _connection = connection;
        Stream = stream;
        Length = length;
    }

    public Stream Stream { get; }

    public long? Length { get; }

    public async ValueTask DisposeAsync()
    {
        try { await Stream.DisposeAsync().ConfigureAwait(false); }
        catch (Exception ex) { ReportCleanup(ex); }
        try { _connection.Dispose(); }
        catch (Exception ex) { ReportCleanup(ex); }
    }

    internal static void ReportCleanup(Exception ex) =>
        System.Diagnostics.Trace.TraceWarning("SFTP resource cleanup failed ({0}).", ex.GetType().Name);
}
