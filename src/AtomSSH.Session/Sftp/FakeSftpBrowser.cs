using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Sftp;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Session.Sftp;

public sealed class FakeSftpBrowser : ISftpBrowser
{
    private readonly SftpProfileUsage _usage = new();
    public bool IsInUse(SshProfileId profile) => _usage.Contains(profile);
    public IReadOnlyList<Guid> GetActiveBrowserIds(SshProfileId profile) => _usage.GetIds(profile);
    public Task<OperationResult<ISftpDirectorySession>> OpenAsync(
        SshProfile profile, ConnectionRoute route, CancellationToken cancellationToken, Guid? requestedId = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(OperationResult<ISftpDirectorySession>.Success(new Session(this, profile, route, _usage.Acquire(profile.Id, requestedId ?? Guid.NewGuid()))));
    }

    private sealed class Session(FakeSftpBrowser browser, SshProfile profile, ConnectionRoute route, IDisposable usage) : ISftpDirectorySession
    {
        public RemotePath Home => new("/");
        public ConnectionRoute Route => route;
        public Task<OperationResult<ulong>> GetAvailableBytesAsync(RemotePath path, CancellationToken token) =>
            Task.FromResult(OperationResult<ulong>.Success(64UL * 1024 * 1024));
        public Task<OperationResult<IReadOnlyList<SftpItem>>> ListAsync(RemotePath path, CancellationToken token) =>
            browser.ListAsync(profile, route, path, token);
        public Task<OperationResult> CreateDirectoryAsync(RemotePath path, CancellationToken token) =>
            browser.CreateDirectoryAsync(profile, route, path, token);
        public Task<OperationResult> DeleteAsync(RemotePath path, CancellationToken token) =>
            browser.DeleteAsync(profile, route, path, token);
        public Task<OperationResult> RenameAsync(RemotePath source, RemotePath target, CancellationToken token) =>
            browser.RenameAsync(profile, route, source, target, token);
        public void Dispose() => usage.Dispose();
    }

    public Task<OperationResult<IReadOnlyList<SftpItem>>> ListAsync(
        SshProfile profile,
        ConnectionRoute route,
        RemotePath path,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<SftpItem> items =
        [
            new SftpItem(new RemotePath(Combine(path, "etc")), "etc", SftpItemKind.Directory, 0, DateTimeOffset.UtcNow, "drwxr-xr-x"),
            new SftpItem(new RemotePath(Combine(path, "app.log")), "app.log", SftpItemKind.File, 1024, DateTimeOffset.UtcNow, "-rw-r--r--")
        ];

        return Task.FromResult(OperationResult<IReadOnlyList<SftpItem>>.Success(items));
    }

    public Task<OperationResult> DeleteAsync(
        SshProfile profile,
        ConnectionRoute route,
        RemotePath path,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> CreateDirectoryAsync(
        SshProfile profile,
        ConnectionRoute route,
        RemotePath path,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> RenameAsync(
        SshProfile profile,
        ConnectionRoute route,
        RemotePath sourcePath,
        RemotePath targetPath,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(OperationResult.Success());
    }

    private static string Combine(RemotePath path, string name)
    {
        var root = string.IsNullOrWhiteSpace(path.Value) ? "/" : path.Value.TrimEnd('/');
        return root == "/" ? "/" + name : root + "/" + name;
    }
}
