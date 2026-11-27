using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Session.Connections;
using AtomSSH.Session.Errors;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace AtomSSH.Session.Sftp;

internal sealed class SshNetSftpWriteLease(SshNetClientConnection<SftpClient> connection, Stream stream,
    string temporary, RemotePath destination, TransferOverwritePolicy policy) : ISftpWriteLease
{
    private bool _closed;
    private bool _committed;
    public Stream Stream => stream;
    public long? Length => null;

    public async Task<OperationResult<RemotePath>> CommitAsync(CancellationToken token)
    {
        var candidate = destination.Value;
        try
        {
            await stream.FlushAsync(token).ConfigureAwait(false);
            await CloseStreamAsync().ConfigureAwait(false);
            var prefix = candidate[..(candidate.LastIndexOf('/') + 1)];
            var name = candidate[prefix.Length..];
            for (var suffix = 0; ; suffix++)
            {
                candidate = suffix == 0 ? destination.Value : prefix + SshNetSftpFileTransfer.SuffixedName(name, suffix);
                var exists = await connection.Client.ExistsAsync(candidate, token).ConfigureAwait(false);
                if (exists && policy == TransferOverwritePolicy.Rename) continue;
                if (exists && policy == TransferOverwritePolicy.FailIfExists)
                    return OperationResult<RemotePath>.Failure(new SshError(SshErrorKind.Path, "Destination already exists.", candidate));
                token.ThrowIfCancellationRequested();
                try
                {
                    // Once sent, the server's rename acknowledgement determines delivery.
                    if (exists && policy == TransferOverwritePolicy.Overwrite)
                        connection.Client.RenameFile(temporary, candidate, isPosix: true);
                    else
                        await connection.Client.RenameFileAsync(temporary, candidate, CancellationToken.None).ConfigureAwait(false);
                    _committed = true;
                    return OperationResult<RemotePath>.Success(new RemotePath(candidate));
                }
                catch (Exception ex) when (ex is SshConnectionException or SshOperationTimeoutException or IOException
                    or System.Net.Sockets.SocketException || !connection.Client.IsConnected)
                {
                    return OperationResult<RemotePath>.Failure(new SshError(SshErrorKind.DeliveryUnconfirmed,
                        "The server did not confirm the final rename. Verify the destination before retrying.", candidate));
                }
                catch (SshException) when (policy == TransferOverwritePolicy.Rename)
                {
                    if (!await connection.Client.ExistsAsync(candidate, token).ConfigureAwait(false)) throw;
                }
            }
        }
        catch (Exception ex) { return OperationResult<RemotePath>.Failure(SshNetErrorMapper.Map(ex)); }
    }

    private async ValueTask CloseStreamAsync()
    {
        if (_closed) return;
        _closed = true;
        await stream.DisposeAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        try { await CloseStreamAsync().ConfigureAwait(false); }
        catch (Exception ex) { SshNetSftpFileStreamLease.ReportCleanup(ex); }
        try
        {
            if (!_committed && connection.Client.IsConnected)
            {
                try { await connection.Client.DeleteFileAsync(temporary, CancellationToken.None).ConfigureAwait(false); }
                catch (SftpPathNotFoundException) { }
            }
        }
        catch (Exception ex) { SshNetSftpFileStreamLease.ReportCleanup(ex); }
        try { connection.Dispose(); }
        catch (Exception ex) { SshNetSftpFileStreamLease.ReportCleanup(ex); }
    }
}
