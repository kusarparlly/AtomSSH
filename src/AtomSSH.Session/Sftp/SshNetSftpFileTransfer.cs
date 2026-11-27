using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Session.Errors;

namespace AtomSSH.Session.Sftp;

internal sealed class SshNetSftpFileTransfer(SshNetSftpClientFactory factory) : ISftpFileTransfer
{
    public async Task<OperationResult<TransferDelivery>> UploadAsync(SshProfile profile, ConnectionRoute route,
        LocalPath localPath, RemotePath remotePath, TransferOverwritePolicy policy, CancellationToken token, TransferStreamCopy? copy = null)
    {
        try
        {
            await using var input = new FileStream(localPath.Value, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            var opened = await OpenWriteAsync(profile, route, remotePath, policy, token).ConfigureAwait(false);
            if (!opened.Succeeded) return OperationResult<TransferDelivery>.Failure(opened.Error!);
            await using var output = opened.Value!;
            if (copy is null) await input.CopyToAsync(output.Stream, token).ConfigureAwait(false);
            else await copy(input, output.Stream, input.Length, token).ConfigureAwait(false);
            var bytes = input.Position;
            var commit = await output.CommitAsync(token).ConfigureAwait(false);
            return commit.Succeeded
                ? OperationResult<TransferDelivery>.Success(new TransferDelivery(bytes, commit.Value.Value))
                : OperationResult<TransferDelivery>.Failure(commit.Error!);
        }
        catch (Exception ex) { return OperationResult<TransferDelivery>.Failure(SshNetErrorMapper.Map(ex)); }
    }

    public async Task<OperationResult<TransferDelivery>> DownloadAsync(SshProfile profile, ConnectionRoute route,
        RemotePath remotePath, LocalPath localPath, TransferOverwritePolicy policy, CancellationToken token, TransferStreamCopy? copy = null)
    {
        string? ownedTemp = null;
        try
        {
            var opened = await OpenReadAsync(profile, route, remotePath, token).ConfigureAwait(false);
            if (!opened.Succeeded) return OperationResult<TransferDelivery>.Failure(opened.Error!);
            await using var input = opened.Value!;
            var destination = Path.GetFullPath(localPath.Value);
            var directory = Path.GetDirectoryName(destination)!;
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, $".atomssh-{Guid.NewGuid():N}.part");
            long bytes;
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                ownedTemp = temporary;
                if (copy is null) await input.Stream.CopyToAsync(output, token).ConfigureAwait(false);
                else await copy(input.Stream, output, input.Length, token).ConfigureAwait(false);
                await output.FlushAsync(token).ConfigureAwait(false);
                bytes = output.Length;
            }
            for (int suffix = 0; ; suffix++)
            {
                token.ThrowIfCancellationRequested();
                var candidate = suffix == 0 ? destination : Path.Combine(directory, SuffixedName(Path.GetFileName(destination), suffix));
                try
                {
                    File.Move(temporary, candidate, policy == TransferOverwritePolicy.Overwrite);
                    ownedTemp = null;
                    return OperationResult<TransferDelivery>.Success(new TransferDelivery(bytes, candidate));
                }
                catch (IOException) when (policy == TransferOverwritePolicy.Rename && (File.Exists(candidate) || Directory.Exists(candidate))) { }
            }
        }
        catch (Exception ex) { return OperationResult<TransferDelivery>.Failure(SshNetErrorMapper.Map(ex)); }
        finally
        {
            if (ownedTemp is not null)
            {
                try { File.Delete(ownedTemp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    SshNetSftpFileStreamLease.ReportCleanup(ex);
                }
            }
        }
    }

    public async Task<OperationResult<ISftpFileStreamLease>> OpenReadAsync(SshProfile profile, ConnectionRoute route,
        RemotePath remotePath, CancellationToken token)
    {
        var opened = await factory.CreateConnectedAsync(profile, route, token).ConfigureAwait(false);
        if (!opened.Succeeded) return OperationResult<ISftpFileStreamLease>.Failure(opened.Error!);
        var connection = opened.Value!;
        try
        {
            var attributes = await connection.Client.GetAttributesAsync(remotePath.Value, token).ConfigureAwait(false);
            var stream = await connection.Client.OpenAsync(remotePath.Value, FileMode.Open, FileAccess.Read, token).ConfigureAwait(false);
            return OperationResult<ISftpFileStreamLease>.Success(new SshNetSftpFileStreamLease(connection, stream, attributes.Size));
        }
        catch (Exception ex)
        {
            connection.Dispose();
            return OperationResult<ISftpFileStreamLease>.Failure(SshNetErrorMapper.Map(ex));
        }
    }

    public async Task<OperationResult<ISftpWriteLease>> OpenWriteAsync(SshProfile profile, ConnectionRoute route,
        RemotePath remotePath, TransferOverwritePolicy policy, CancellationToken token)
    {
        var opened = await factory.CreateConnectedAsync(profile, route, token).ConfigureAwait(false);
        if (!opened.Succeeded) return OperationResult<ISftpWriteLease>.Failure(opened.Error!);
        var connection = opened.Value!;
        try
        {
            var directoryPrefix = remotePath.Value[..(remotePath.Value.LastIndexOf('/') + 1)];
            var temporary = $"{directoryPrefix}.atomssh-{Guid.NewGuid():N}.part";
            var stream = await connection.Client.OpenAsync(temporary, FileMode.CreateNew, FileAccess.Write, token).ConfigureAwait(false);
            return OperationResult<ISftpWriteLease>.Success(new SshNetSftpWriteLease(connection, stream, temporary, remotePath, policy));
        }
        catch (Exception ex)
        {
            connection.Dispose();
            return OperationResult<ISftpWriteLease>.Failure(SshNetErrorMapper.Map(ex));
        }
    }

    internal static string SuffixedName(string name, int suffix)
    {
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? $"{name} ({suffix})" : $"{name[..dot]} ({suffix}){name[dot..]}";
    }
}
