using AtomSSH.Core.Credentials;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.Network;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Sftp;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Core.Ports;

public interface IHostKeyInteraction
{
    Task<bool> ConfirmAsync(HostKeyObservation observation, CancellationToken cancellationToken);
}

public interface IHostKeyReview
{
    Task<OperationResult<KnownHostEntry>> ReviewAsync(HostKeyObservation observation, CancellationToken cancellationToken);
}

public interface ICredentialResolver
{
    Task<OperationResult<CredentialLease>> ResolveAsync(CredentialRef credentialRef, CancellationToken cancellationToken);
}

public interface ISshSessionRuntime
{
    Task<OperationResult<ITerminalChannel>> OpenTerminalChannelAsync(SshSessionInstanceId sessionId, TerminalSize size, CancellationToken cancellationToken);
    Task<OperationResult> CloseTerminalChannelAsync(SshSessionInstanceId sessionId, TerminalChannelId channelId, CancellationToken cancellationToken);

    Task<OperationResult<SshSessionInstanceId>> OpenTerminalAsync(SshProfile profile, ConnectionRoute route,
        CancellationToken cancellationToken, SshSessionInstanceId? requestedId = null);

    Task<OperationResult<ITerminalChannel>> GetTerminalChannelAsync(SshSessionInstanceId sessionId, CancellationToken cancellationToken);

    Task<OperationResult<SshSessionSnapshot>> GetSnapshotAsync(SshSessionInstanceId sessionId, CancellationToken cancellationToken);

    Task<OperationResult<IReadOnlyList<SshSessionSnapshot>>> ListSnapshotsAsync(CancellationToken cancellationToken);

    Task<OperationResult> CloseAsync(SshSessionInstanceId sessionId, CancellationToken cancellationToken);
}

public interface ISshSessionFactory
{
    Task<OperationResult<SshSessionInstanceId>> OpenAsync(SshProfile profile, ConnectionRoute route, CancellationToken cancellationToken);
}

public interface ITerminalChannel
{
    TerminalChannelSettings Settings { get; }
    TerminalChannelId Id { get; }
    SshSessionInstanceId SessionId { get; }

    Task<OperationResult<int>> ReadAsync(Memory<byte> output, CancellationToken cancellationToken);

    Task<OperationResult> SendAsync(ReadOnlyMemory<byte> input, CancellationToken cancellationToken);

    Task<OperationResult> ResizeAsync(TerminalSize size, CancellationToken cancellationToken);
}

public interface ISftpBrowser
{
    bool IsInUse(SshProfileId profile);
    IReadOnlyList<Guid> GetActiveBrowserIds(SshProfileId profile);
    Task<OperationResult<ISftpDirectorySession>> OpenAsync(SshProfile profile, ConnectionRoute route,
        CancellationToken cancellationToken, Guid? requestedId = null);

    Task<OperationResult<IReadOnlyList<SftpItem>>> ListAsync(SshProfile profile, ConnectionRoute route, RemotePath path, CancellationToken cancellationToken);

    Task<OperationResult> CreateDirectoryAsync(SshProfile profile, ConnectionRoute route, RemotePath path, CancellationToken cancellationToken);

    Task<OperationResult> DeleteAsync(SshProfile profile, ConnectionRoute route, RemotePath path, CancellationToken cancellationToken);

    Task<OperationResult> RenameAsync(SshProfile profile, ConnectionRoute route, RemotePath sourcePath, RemotePath targetPath, CancellationToken cancellationToken);
}

public interface ISftpDirectorySession : IDisposable
{
    ConnectionRoute Route { get; }
    RemotePath Home { get; }

    Task<OperationResult<ulong>> GetAvailableBytesAsync(RemotePath path, CancellationToken cancellationToken);

    Task<OperationResult<IReadOnlyList<SftpItem>>> ListAsync(RemotePath path, CancellationToken cancellationToken);

    Task<OperationResult> CreateDirectoryAsync(RemotePath path, CancellationToken cancellationToken);

    Task<OperationResult> DeleteAsync(RemotePath path, CancellationToken cancellationToken);

    Task<OperationResult> RenameAsync(RemotePath source, RemotePath target, CancellationToken cancellationToken);
}

public interface ISftpFileTransfer
{
    Task<OperationResult<TransferDelivery>> UploadAsync(
        SshProfile profile,
        ConnectionRoute route,
        LocalPath localPath,
        RemotePath remotePath,
        TransferOverwritePolicy overwritePolicy,
        CancellationToken cancellationToken,
        TransferStreamCopy? copy = null);

    Task<OperationResult<TransferDelivery>> DownloadAsync(
        SshProfile profile,
        ConnectionRoute route,
        RemotePath remotePath,
        LocalPath localPath,
        TransferOverwritePolicy overwritePolicy,
        CancellationToken cancellationToken,
        TransferStreamCopy? copy = null);

    Task<OperationResult<ISftpFileStreamLease>> OpenReadAsync(
        SshProfile profile,
        ConnectionRoute route,
        RemotePath remotePath,
        CancellationToken cancellationToken);

    Task<OperationResult<ISftpWriteLease>> OpenWriteAsync(
        SshProfile profile,
        ConnectionRoute route,
        RemotePath remotePath,
        TransferOverwritePolicy overwritePolicy,
        CancellationToken cancellationToken);
}

public interface ISftpFileStreamLease : IAsyncDisposable
{
    Stream Stream { get; }

    long? Length { get; }
}

public interface ISftpWriteLease : ISftpFileStreamLease
{
    Task<OperationResult<RemotePath>> CommitAsync(CancellationToken cancellationToken);
}

public interface IPortForwardRuntime
{
    Task<OperationResult<PortForwardInstanceId>> StartOnSessionAsync(PortForwardProfile profile, SshSessionInstanceId session,
        CancellationToken token, PortForwardInstanceId? requestedId = null);

    Task<OperationResult<PortForwardInstanceId>> StartAsync(PortForwardProfile profile, ConnectionRoute route,
        CancellationToken cancellationToken, PortForwardInstanceId? requestedId = null);

    Task<OperationResult<IReadOnlyList<PortForwardStatus>>> ListAsync(CancellationToken cancellationToken);

    Task<OperationResult> StopAsync(PortForwardInstanceId instanceId, CancellationToken cancellationToken);
}

public interface IConnectionRoutePlanner
{
    Task<OperationResult<ConnectionRoute>> PlanAsync(ConnectionRoutePlanningRequest request, CancellationToken cancellationToken);
}

public interface INetworkDiagnosticsService
{
    Task<OperationResult<NetworkDiagnosticResult>> DiagnoseAsync(ConnectionRoute route, CancellationToken cancellationToken);
}

public interface ITransferTaskScheduler
{
    bool AllPaused { get; }
    Task StopAsync(CancellationToken cancellationToken);

    Task<OperationResult> SetPausedAsync(TransferTaskId? taskId, bool paused, CancellationToken cancellationToken);

    Task SetConcurrencyAsync(int maximum, CancellationToken cancellationToken);

    Task<OperationResult> SubmitAsync(SftpTransferTask task, TransferExecutionPlan executionPlan, CancellationToken cancellationToken);

    Task<OperationResult> SubmitAsync(RemoteCopyTask task, TransferExecutionPlan executionPlan, CancellationToken cancellationToken);

    Task<OperationResult> RetryAsync(SftpTransferTask task, TransferExecutionPlan executionPlan, CancellationToken cancellationToken);

    Task<OperationResult> RetryAsync(RemoteCopyTask task, TransferExecutionPlan executionPlan, CancellationToken cancellationToken);

    Task<OperationResult> CancelAsync(TransferTaskId taskId, CancellationToken cancellationToken);
}

public interface ITransferProgressObserver
{
    ValueTask OnSavedAsync(TransferProgress progress);
}
