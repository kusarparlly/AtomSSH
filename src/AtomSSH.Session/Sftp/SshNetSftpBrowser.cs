using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Sftp;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Session.Connections;
using AtomSSH.Session.Errors;
using Renci.SshNet;
using Renci.SshNet.Sftp;

namespace AtomSSH.Session.Sftp;

internal sealed class SshNetSftpBrowser(SshNetSftpClientFactory factory) : ISftpBrowser
{
    private readonly SftpProfileUsage _usage = new();
    public bool IsInUse(SshProfileId profile) => _usage.Contains(profile);
    public IReadOnlyList<Guid> GetActiveBrowserIds(SshProfileId profile) => _usage.GetIds(profile);
    public async Task<OperationResult<ISftpDirectorySession>> OpenAsync(
        SshProfile profile, ConnectionRoute route, CancellationToken cancellationToken, Guid? requestedId = null)
    {
        var use = _usage.Acquire(profile.Id, requestedId ?? Guid.NewGuid());
        try
        {
            var result = await factory.CreateConnectedAsync(profile, route, cancellationToken).ConfigureAwait(false);
            if (result.Succeeded)
                return OperationResult<ISftpDirectorySession>.Success(new DirectorySession(result.Value!, route, use));
            use.Dispose();
            return OperationResult<ISftpDirectorySession>.Failure(result.Error!);
        }
        catch { use.Dispose(); throw; }
    }

    public async Task<OperationResult<IReadOnlyList<SftpItem>>> ListAsync(
        SshProfile profile, ConnectionRoute route, RemotePath path, CancellationToken token)
    {
        var opened = await OpenAsync(profile, route, token).ConfigureAwait(false);
        if (!opened.Succeeded)
            return OperationResult<IReadOnlyList<SftpItem>>.Failure(opened.Error!);
        using var session = opened.Value!;
        return await session.ListAsync(path, token).ConfigureAwait(false);
    }

    public Task<OperationResult> CreateDirectoryAsync(SshProfile profile, ConnectionRoute route, RemotePath path, CancellationToken token) =>
        WithSessionAsync(profile, route, token, session => session.CreateDirectoryAsync(path, token));

    public Task<OperationResult> DeleteAsync(SshProfile profile, ConnectionRoute route, RemotePath path, CancellationToken token) =>
        WithSessionAsync(profile, route, token, session => session.DeleteAsync(path, token));

    public Task<OperationResult> RenameAsync(SshProfile profile, ConnectionRoute route, RemotePath source, RemotePath target, CancellationToken token) =>
        WithSessionAsync(profile, route, token, session => session.RenameAsync(source, target, token));

    private async Task<OperationResult> WithSessionAsync(SshProfile profile, ConnectionRoute route,
        CancellationToken token, Func<ISftpDirectorySession, Task<OperationResult>> action)
    {
        var opened = await OpenAsync(profile, route, token).ConfigureAwait(false);
        if (!opened.Succeeded)
            return OperationResult.Failure(opened.Error!);
        using var session = opened.Value!;
        return await action(session).ConfigureAwait(false);
    }

    private sealed class DirectorySession(SshNetClientConnection<SftpClient> connection, ConnectionRoute route, IDisposable usage) : ISftpDirectorySession
    {
        public ConnectionRoute Route => route;
        public RemotePath Home => new(connection.Client.WorkingDirectory);

        public async Task<OperationResult<ulong>> GetAvailableBytesAsync(RemotePath path, CancellationToken token)
        {
            try
            {
                var info = await connection.Client.GetStatusAsync(path.Value, token).ConfigureAwait(false);
                return OperationResult<ulong>.Success(checked(info.BlockSize * info.AvailableBlocks));
            }
            catch (Exception ex) { return OperationResult<ulong>.Failure(SshNetErrorMapper.Map(ex)); }
        }

        public async Task<OperationResult<IReadOnlyList<SftpItem>>> ListAsync(RemotePath path, CancellationToken token)
        {
            try
            {
                var items = new List<SftpItem>();
                await foreach (var file in connection.Client.ListDirectoryAsync(path.Value, token).ConfigureAwait(false))
                {
                    if (file.Name is "." or "..")
                        continue;
                    items.Add(new SftpItem(new RemotePath(file.FullName), file.Name, Kind(file), file.Length,
                        file.LastWriteTimeUtc, Permissions(file)));
                }
                return OperationResult<IReadOnlyList<SftpItem>>.Success(items);
            }
            catch (Exception exception)
            {
                return OperationResult<IReadOnlyList<SftpItem>>.Failure(SshNetErrorMapper.Map(exception));
            }
        }

        public Task<OperationResult> CreateDirectoryAsync(RemotePath path, CancellationToken token) =>
            ExecuteAsync(() => connection.Client.CreateDirectoryAsync(path.Value, token));

        public Task<OperationResult> RenameAsync(RemotePath source, RemotePath target, CancellationToken token) =>
            ExecuteAsync(() => connection.Client.RenameFileAsync(source.Value, target.Value, token));

        public Task<OperationResult> DeleteAsync(RemotePath path, CancellationToken token) =>
            ExecuteAsync(() => connection.Client.DeleteAsync(path.Value, token));

        private static async Task<OperationResult> ExecuteAsync(Func<Task> operation)
        {
            try
            {
                await operation().ConfigureAwait(false);
                return OperationResult.Success();
            }
            catch (Exception exception)
            {
                return OperationResult.Failure(SshNetErrorMapper.Map(exception));
            }
        }

        private static string Permissions(ISftpFile file)
        {
            static string Triplet(bool read, bool write, bool execute) =>
                $"{(read ? 'r' : '-')}{(write ? 'w' : '-')}{(execute ? 'x' : '-')}";
            return Triplet(file.OwnerCanRead, file.OwnerCanWrite, file.OwnerCanExecute)
                + Triplet(file.GroupCanRead, file.GroupCanWrite, file.GroupCanExecute)
                + Triplet(file.OthersCanRead, file.OthersCanWrite, file.OthersCanExecute);
        }

        private static SftpItemKind Kind(ISftpFile file)
        {
            if (file.IsSymbolicLink) return SftpItemKind.SymbolicLink;
            if (file.IsDirectory) return SftpItemKind.Directory;
            return file.IsRegularFile ? SftpItemKind.File : SftpItemKind.Other;
        }

        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { connection.Dispose(); }
            finally { usage.Dispose(); }
        }
    }
}
