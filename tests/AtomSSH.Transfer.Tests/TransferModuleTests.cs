using AtomSSH.Core.Credentials;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Transfer;
using AtomSSH.Transfer.DependencyInjection;
using AtomSSH.Transfer.Scheduling;
using Microsoft.Extensions.DependencyInjection;

namespace AtomSSH.Transfer.Tests;

public sealed class TransferModuleTests
{
    [Fact]
    public void AddAtomSSHTransferReturnsSameServiceCollection()
    {
        var services = new ServiceCollection();

        var result = services.AddAtomSSHTransfer();

        Assert.Same(services, result);
        Assert.Equal("AtomSSH.Transfer", TransferModule.Name);
        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(ITransferTaskScheduler)
            && descriptor.ImplementationType == typeof(SftpTransferTaskScheduler)
            && descriptor.Lifetime == ServiceLifetime.Singleton);
    }

    [Fact]
    public void AddAtomSSHRealTransferRegistersSftpScheduler()
    {
        var services = new ServiceCollection();

        services.AddAtomSSHRealTransfer();

        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(ITransferTaskScheduler)
            && descriptor.ImplementationType == typeof(SftpTransferTaskScheduler)
            && descriptor.Lifetime == ServiceLifetime.Singleton);
    }

    [Fact]
    public void AddAtomSSHFakeTransferRegistersFakeScheduler()
    {
        var services = new ServiceCollection();

        services.AddAtomSSHFakeTransfer();

        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(ITransferTaskScheduler)
            && descriptor.ImplementationType == typeof(FakeTransferTaskScheduler)
            && descriptor.Lifetime == ServiceLifetime.Singleton);
    }

    [Fact]
    public async Task SftpTransferSchedulerUploadsAndSavesProgress()
    {
        var profile = CreateProfile();
        var task = CreateTask(profile.Id, TransferDirection.Upload);
        var stateStore = new InMemoryTransferStateStore();
        var fileTransfer = new StubSftpFileTransfer(123);
        var scheduler = new SftpTransferTaskScheduler(
            new StubProfileRepository(profile),
            fileTransfer,
            stateStore);

        var result = await scheduler.SubmitAsync(task, CreatePlan(task.Id, profile.Endpoint), CancellationToken.None);

        Assert.True(result.Succeeded);
        await stateStore.Terminal;
        Assert.True(fileTransfer.UploadCalled);
        Assert.False(fileTransfer.DownloadCalled);
        Assert.Contains(stateStore.Progress, progress => progress.Status == TransferStatus.Running);
        Assert.Contains(stateStore.Progress, progress =>
            progress.Status == TransferStatus.Succeeded
            && progress.BytesTransferred == 123
            && progress.TotalBytes == 123);
    }

    [Fact]
    public async Task SftpTransferSchedulerDownloadsAndSavesProgress()
    {
        var profile = CreateProfile();
        var task = CreateTask(profile.Id, TransferDirection.Download);
        var stateStore = new InMemoryTransferStateStore();
        var fileTransfer = new StubSftpFileTransfer(456);
        var scheduler = new SftpTransferTaskScheduler(
            new StubProfileRepository(profile),
            fileTransfer,
            stateStore);

        var result = await scheduler.SubmitAsync(task, CreatePlan(task.Id, profile.Endpoint), CancellationToken.None);

        Assert.True(result.Succeeded);
        await stateStore.Terminal;
        Assert.False(fileTransfer.UploadCalled);
        Assert.True(fileTransfer.DownloadCalled);
        Assert.Contains(stateStore.Progress, progress =>
            progress.Status == TransferStatus.Succeeded
            && progress.BytesTransferred == 456
            && progress.TotalBytes == 456);
    }

    [Fact]
    public async Task SftpTransferSchedulerSavesCancelledWhenFileTransferIsCancelled()
    {
        var profile = CreateProfile();
        var task = CreateTask(profile.Id, TransferDirection.Upload);
        var stateStore = new InMemoryTransferStateStore();
        var fileTransfer = new StubSftpFileTransfer(0)
        {
            UploadException = new OperationCanceledException("password=cancelled")
        };
        var scheduler = new SftpTransferTaskScheduler(
            new StubProfileRepository(profile),
            fileTransfer,
            stateStore);

        var result = await scheduler.SubmitAsync(task, CreatePlan(task.Id, profile.Endpoint), CancellationToken.None);

        Assert.True(result.Succeeded);
        var terminal = await stateStore.Terminal;
        Assert.Contains(stateStore.Progress, progress =>
            progress.Status == TransferStatus.Cancelled
            && progress.LastError?.Kind == SshErrorKind.Cancelled);
        Assert.DoesNotContain("password=cancelled", terminal.LastError!.Detail ?? "");
    }

    [Fact]
    public async Task SftpTransferSchedulerSavesFailedWithRedactedErrorWhenFileTransferThrows()
    {
        var profile = CreateProfile();
        var task = CreateTask(profile.Id, TransferDirection.Upload);
        var stateStore = new InMemoryTransferStateStore();
        var fileTransfer = new StubSftpFileTransfer(0)
        {
            UploadException = new InvalidOperationException("token=abc")
        };
        var scheduler = new SftpTransferTaskScheduler(
            new StubProfileRepository(profile),
            fileTransfer,
            stateStore);

        var result = await scheduler.SubmitAsync(task, CreatePlan(task.Id, profile.Endpoint), CancellationToken.None);

        Assert.True(result.Succeeded);
        var terminal = await stateStore.Terminal;
        Assert.Contains(stateStore.Progress, progress =>
            progress.Status == TransferStatus.Failed
            && progress.LastError?.Kind == SshErrorKind.Internal);
        Assert.DoesNotContain("abc", terminal.LastError!.Detail);
    }

    [Fact]
    public async Task SftpTransferSchedulerCopiesRemoteToRemoteUsingLocalRelay()
    {
        var source = CreateProfile("source", "source.internal");
        var target = CreateProfile("target", "target.internal");
        var task = new RemoteCopyTask(
            TransferTaskId.New(),
            source.Id,
            target.Id,
            new RemotePath("/var/source.log"),
            new RemotePath("/tmp/source.log"),
            RemoteCopyMode.LocalRelay,
            TransferOverwritePolicy.Overwrite,
            DateTimeOffset.UtcNow,
            TransferStatus.Pending);
        var stateStore = new InMemoryTransferStateStore();
        var fileTransfer = new StubSftpFileTransfer(0)
        {
            ReadBytes = "relay-data"u8.ToArray()
        };
        var scheduler = new SftpTransferTaskScheduler(
            new StubProfileRepository(source, target),
            fileTransfer,
            stateStore);

        var result = await scheduler.SubmitAsync(
            task,
            new TransferExecutionPlan(
                task.Id,
                new ConnectionRoute(ConnectionRouteKind.Direct, source.Endpoint, Array.Empty<JumpHostRoute>()),
                new ConnectionRoute(ConnectionRouteKind.Direct, target.Endpoint, Array.Empty<JumpHostRoute>())),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        await stateStore.Terminal;
        Assert.Equal(fileTransfer.ReadBytes, fileTransfer.WrittenBytes);
        Assert.Contains(stateStore.Progress, progress => progress.Status == TransferStatus.Running);
        Assert.Contains(stateStore.Progress, progress =>
            progress.Status == TransferStatus.Succeeded
            && progress.BytesTransferred == fileTransfer.ReadBytes.Length
            && progress.TotalBytes == fileTransfer.ReadBytes.Length);
    }

    [Fact]
    public async Task SftpTransferSchedulerRejectsCancelForTaskThatIsNotRunning()
    {
        var profile = CreateProfile();
        var stateStore = new InMemoryTransferStateStore();
        var scheduler = new SftpTransferTaskScheduler(
            new StubProfileRepository(profile),
            new StubSftpFileTransfer(0),
            stateStore);

        var result = await scheduler.CancelAsync(TransferTaskId.New(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(SshErrorKind.Validation, result.Error?.Kind);
        Assert.Empty(stateStore.Progress);
    }

    [Fact]
    public async Task AdmissionAndCancellationAreIndependentForQueuedAndRunningTasks()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var page = new CancellationTokenSource();
        var token = timeout.Token;
        var profile = CreateProfile();
        var rows = new InMemoryTransferStateStore();
        var started = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>();
        var fourRunning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new StubSftpFileTransfer(1)
        {
            OnUpload = async (path, workerToken) =>
        {
            started.TryAdd(path.Value, 0);
            if (started.Count == 4) fourRunning.TrySetResult();
            await finish.Task.WaitAsync(workerToken);
        }
        };
        var scheduler = new SftpTransferTaskScheduler(new StubProfileRepository(profile), adapter, rows);
        var tasks = Enumerable.Range(0, 5).Select(i => CreateTask(profile.Id, TransferDirection.Upload)
            with
        { RemotePath = new RemotePath($"/file-{i}") }).ToArray();
        foreach (var task in tasks.Take(4))
            Assert.True((await scheduler.SubmitAsync(task, CreatePlan(task.Id, profile.Endpoint), page.Token)).Succeeded);
        await fourRunning.Task.WaitAsync(token);
        var queued = tasks[4];
        Assert.True((await scheduler.SubmitAsync(queued, CreatePlan(queued.Id, profile.Endpoint), page.Token)).Succeeded);
        page.Cancel();
        Assert.True((await scheduler.CancelAsync(queued.Id, token)).Succeeded);
        Assert.False(started.ContainsKey(queued.RemotePath.Value));
        Assert.True((await scheduler.CancelAsync(tasks[0].Id, token)).Succeeded);
        Assert.Equal(TransferStatus.Cancelled, rows.Progress.Last(row => row.TaskId == tasks[0].Id).Status);
        Assert.All(tasks.Skip(1).Take(3), task =>
            Assert.Equal(TransferStatus.Running, rows.Progress.Last(row => row.TaskId == task.Id).Status));
        finish.SetResult();
        await scheduler.StopAsync(token);
        Assert.Equal(TransferStatus.Cancelled, rows.Progress.Last(row => row.TaskId == queued.Id).Status);
        Assert.False((await scheduler.SubmitAsync(queued, CreatePlan(queued.Id, profile.Endpoint), token)).Succeeded);
    }

    [Fact]
    public async Task PausingReleasesSlotAndResumingContinuesTheSameOpenStream()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = timeout.Token;
        var profile = CreateProfile();
        var rows = new InMemoryTransferStateStore();
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishOther = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] data = Enumerable.Range(0, 170000).Select(n => (byte)n).ToArray();
        using var output = new MemoryStream();
        var opens = 0;
        var adapter = new StubSftpFileTransfer(0)
        {
            CopyUpload = async (path, copy, ct) =>
        {
            if (path.Value != "/first")
            {
                otherStarted.TrySetResult();
                await finishOther.Task.WaitAsync(ct);
                return 0;
            }
            Interlocked.Increment(ref opens);
            using var input = new GatedInput(data, readStarted, allowRead);
            return await copy(input, output, data.Length, ct);
        }
        };
        var scheduler = new SftpTransferTaskScheduler(new StubProfileRepository(profile), adapter, rows);
        await scheduler.SetConcurrencyAsync(1, token);
        var first = CreateTask(profile.Id, TransferDirection.Upload) with { RemotePath = new RemotePath("/first") };
        var second = CreateTask(profile.Id, TransferDirection.Upload);
        Assert.True((await scheduler.SubmitAsync(first, CreatePlan(first.Id, profile.Endpoint), token)).Succeeded);
        await readStarted.Task.WaitAsync(token);
        Assert.True((await scheduler.SubmitAsync(second, CreatePlan(second.Id, profile.Endpoint), token)).Succeeded);
        var pause = scheduler.SetPausedAsync(first.Id, true, token);
        Assert.False(pause.IsCompleted);
        allowRead.SetResult();
        Assert.True((await pause).Succeeded);
        await otherStarted.Task.WaitAsync(token);
        var parkedAt = rows.Progress.Last(row => row.TaskId == first.Id);
        Assert.Equal(TransferStatus.Paused, parkedAt.Status);
        Assert.InRange(parkedAt.BytesTransferred, 1, data.Length - 1);
        Assert.True((await scheduler.SetPausedAsync(first.Id, false, token)).Succeeded);
        Assert.Equal(parkedAt.BytesTransferred, output.Length);
        finishOther.SetResult();
        while (!rows.Progress.Any(row => row.TaskId == first.Id && row.Status == TransferStatus.Succeeded))
            await Task.Delay(5, token);
        Assert.Equal(1, opens);
        Assert.Equal(data, output.ToArray());
        await scheduler.StopAsync(token);
    }

    private sealed class GatedInput(byte[] data, TaskCompletionSource started, TaskCompletionSource release) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private static SftpTransferTask CreateTask(SshProfileId profileId, TransferDirection direction)
    {
        return new SftpTransferTask(
            TransferTaskId.New(),
            profileId,
            direction,
            new LocalPath("C:\\temp\\atomssh.txt"),
            new RemotePath("/tmp/atomssh.txt"),
            TransferOverwritePolicy.Overwrite,
            DateTimeOffset.UtcNow,
            TransferStatus.Pending);
    }

    private static SshProfile CreateProfile()
    {
        return CreateProfile("example", "example.internal");
    }

    private static SshProfile CreateProfile(string name, string host)
    {
        return new SshProfile(
            SshProfileId.New(),
            name,
            new SshEndpoint(new HostName(host), 22),
            "ops",
            SshAuthMethod.Password,
            CredentialRef.New(),
            Group: null,
            TerminalProfile: null);
    }

    private static TransferExecutionPlan CreatePlan(TransferTaskId taskId, SshEndpoint endpoint)
    {
        return new TransferExecutionPlan(
            taskId,
            new ConnectionRoute(ConnectionRouteKind.Direct, endpoint, Array.Empty<JumpHostRoute>()));
    }

    private sealed class StubProfileRepository : ISshProfileRepository
    {
        private readonly Dictionary<SshProfileId, SshProfile> _profiles;

        public StubProfileRepository(params SshProfile[] profiles)
        {
            _profiles = profiles.ToDictionary(profile => profile.Id);
        }

        public Task<OperationResult<SshProfile?>> GetAsync(SshProfileId id, CancellationToken cancellationToken)
        {
            _profiles.TryGetValue(id, out var profile);
            return Task.FromResult(OperationResult<SshProfile?>.Success(profile));
        }

        public Task<OperationResult<IReadOnlyList<SshProfile>>> ListAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<SshProfile> profiles = _profiles.Values.ToArray();
            return Task.FromResult(OperationResult<IReadOnlyList<SshProfile>>.Success(profiles));
        }

        public Task<OperationResult> SaveAsync(SshProfile profile, CancellationToken cancellationToken)
        {
            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> DeleteAsync(SshProfileId id, CancellationToken cancellationToken)
        {
            return Task.FromResult(OperationResult.Success());
        }
    }

    private sealed class StubSftpFileTransfer : ISftpFileTransfer
    {
        private readonly long _bytes;

        public StubSftpFileTransfer(long bytes)
        {
            _bytes = bytes;
        }

        public bool UploadCalled { get; private set; }

        public bool DownloadCalled { get; private set; }

        public byte[] ReadBytes { get; init; } = [];

        public byte[] WrittenBytes { get; private set; } = [];

        public Exception? UploadException { get; init; }
        public Func<RemotePath, CancellationToken, Task>? OnUpload { get; init; }
        public Func<RemotePath, TransferStreamCopy, CancellationToken, Task<long>>? CopyUpload { get; init; }

        public Exception? DownloadException { get; init; }

        public async Task<OperationResult<TransferDelivery>> UploadAsync(
            SshProfile profile,
            ConnectionRoute route,
            LocalPath localPath,
            RemotePath remotePath,
            TransferOverwritePolicy overwritePolicy,
            CancellationToken cancellationToken,
            TransferStreamCopy? copy = null)
        {
            if (UploadException is not null)
            {
                throw UploadException;
            }

            UploadCalled = true;
            if (OnUpload is not null) await OnUpload(remotePath, cancellationToken);
            var bytes = CopyUpload is null ? _bytes : await CopyUpload(remotePath, copy!, cancellationToken);
            return OperationResult<TransferDelivery>.Success(new TransferDelivery(bytes, remotePath.Value));
        }

        public Task<OperationResult<TransferDelivery>> DownloadAsync(
            SshProfile profile,
            ConnectionRoute route,
            RemotePath remotePath,
            LocalPath localPath,
            TransferOverwritePolicy overwritePolicy,
            CancellationToken cancellationToken,
            TransferStreamCopy? copy = null)
        {
            if (DownloadException is not null)
            {
                throw DownloadException;
            }

            DownloadCalled = true;
            return Task.FromResult(OperationResult<TransferDelivery>.Success(new TransferDelivery(_bytes, localPath.Value)));
        }

        public Task<OperationResult<ISftpFileStreamLease>> OpenReadAsync(
            SshProfile profile,
            ConnectionRoute route,
            RemotePath remotePath,
            CancellationToken cancellationToken)
        {
            ISftpFileStreamLease lease = new MemorySftpFileStreamLease(
                new MemoryStream(ReadBytes, writable: false),
                ReadBytes.Length,
                null);
            return Task.FromResult(OperationResult<ISftpFileStreamLease>.Success(lease));
        }

        public Task<OperationResult<ISftpWriteLease>> OpenWriteAsync(
            SshProfile profile,
            ConnectionRoute route,
            RemotePath remotePath,
            TransferOverwritePolicy overwritePolicy,
            CancellationToken cancellationToken)
        {
            var stream = new MemoryStream();
            ISftpWriteLease lease = new MemorySftpFileStreamLease(
                stream,
                null,
                bytes => WrittenBytes = bytes, remotePath);
            return Task.FromResult(OperationResult<ISftpWriteLease>.Success(lease));
        }
    }

    private sealed class MemorySftpFileStreamLease : ISftpWriteLease
    {
        private readonly Action<byte[]>? _onCommit;
        private readonly RemotePath _destination;

        public MemorySftpFileStreamLease(Stream stream, long? length, Action<byte[]>? onCommit, RemotePath destination = default)
        {
            Stream = stream;
            Length = length;
            _onCommit = onCommit;
            _destination = destination;
        }

        public Stream Stream { get; }

        public long? Length { get; }

        public Task<OperationResult<RemotePath>> CommitAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            _onCommit?.Invoke(((MemoryStream)Stream).ToArray());
            return Task.FromResult(OperationResult<RemotePath>.Success(_destination));
        }

        public ValueTask DisposeAsync() => Stream.DisposeAsync();
    }

    private sealed class InMemoryTransferStateStore : ITransferStateStore
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<TransferProgress> _progress = new();
        private readonly TaskCompletionSource<TransferProgress> _terminal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<TransferProgress> Progress => _progress.ToArray();
        public Task<TransferProgress> Terminal => _terminal.Task.WaitAsync(TimeSpan.FromSeconds(5));

        public Task<OperationResult<IReadOnlyList<TransferProgress>>> ListAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<TransferProgress>>.Success(Progress));
        }

        public Task<OperationResult> SaveAsync(TransferProgress progress, CancellationToken cancellationToken)
        {
            _progress.Enqueue(progress);
            if (progress.Status is not (TransferStatus.Pending or TransferStatus.Running))
                _terminal.TrySetResult(progress);
            return Task.FromResult(OperationResult.Success());
        }
    }
}
