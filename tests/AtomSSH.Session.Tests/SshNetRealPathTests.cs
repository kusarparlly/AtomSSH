using AtomSSH.Core.Credentials;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Session.Connections;
using AtomSSH.Session.HostKeys;
using AtomSSH.Session.PortForwarding;
using AtomSSH.Session.Sftp;
using System.Security.Cryptography;

namespace AtomSSH.Session.Tests;

/// <summary>
/// Phase 12 真实路径测试补充：
/// 私钥 + passphrase 认证参数构造、端口转发生命周期边界、SFTP 浏览错误边界。
/// 完整 happy path（真实 SSH 服务器上的转发/SFTP 操作）属于文档定义的手工验证路径。
/// </summary>
public sealed class SshNetRealPathTests
{
    // ------------------------------------------------------------------
    // 认证参数构造：私钥 + passphrase 变体与兼容性矩阵
    // ------------------------------------------------------------------

    [Fact]
    public void SshNetConnectionInfoFactoryCreatesPrivateKeyWithPassphraseAuthentication()
    {
        using var rsa = RSA.Create(2048);
        var encryptedPem = rsa.ExportEncryptedPkcs8PrivateKeyPem(
            "secret-passphrase",
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 100_000));
        var profile = CreateProfile() with { AuthMethod = SshAuthMethod.PrivateKeyWithPassphrase };
        var credential = new CredentialLease(
            profile.CredentialRef!.Value,
            new PrivateKeyCredentialMaterial(encryptedPem, "secret-passphrase"),
            DateTimeOffset.UtcNow);
        var factory = new SshNetConnectionInfoFactory();

        var result = factory.Create(profile, profile.Endpoint, credential);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Value);
        Assert.Equal("example.internal", result.Value!.Host);
        Assert.Equal(22, result.Value.Port);
    }

    [Fact]
    public void PrivateKeyPreviewDistinguishesMissingOrRejectedPassphraseFromMalformedKey()
    {
        using var rsa = RSA.Create(2048);
        var phrase = Guid.NewGuid().ToString("N");
        var pem = rsa.ExportEncryptedPkcs8PrivateKeyPem(phrase,
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 10000));
        var inspector = new PrivateKeyInspector();
        Assert.True(inspector.Inspect(pem, null).Error?.RequiresPrivateKeyPassphrase);
        Assert.True(inspector.Inspect(pem, "incorrect").Error?.RequiresPrivateKeyPassphrase);
        var decrypted = inspector.Inspect(pem, phrase);
        Assert.True(decrypted.Succeeded);
        Assert.Equal(inspector.Inspect(rsa.ExportRSAPrivateKeyPem(), null).Value, decrypted.Value);
        var malformed = PemEncoding.WriteString("ENCRYPTED PRIVATE KEY", [0x30, 0x00]);
        var error = Assert.IsType<SshError>(inspector.Inspect(malformed, null).Error);
        Assert.False(error.RequiresPrivateKeyPassphrase);
    }

    [Fact]
    public void SshNetConnectionInfoFactoryRejectsPassphraselessKeyForPassphraseProfile()
    {
        using var rsa = RSA.Create(2048);
        var profile = CreateProfile() with { AuthMethod = SshAuthMethod.PrivateKeyWithPassphrase };
        var credential = new CredentialLease(
            profile.CredentialRef!.Value,
            new PrivateKeyCredentialMaterial(rsa.ExportRSAPrivateKeyPem(), null),
            DateTimeOffset.UtcNow);
        var factory = new SshNetConnectionInfoFactory();

        var result = factory.Create(profile, profile.Endpoint, credential);

        Assert.False(result.Succeeded);
        Assert.Equal(SshErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public void SshNetConnectionInfoFactoryRejectsPassphraseKeyForPlainPrivateKeyProfile()
    {
        using var rsa = RSA.Create(2048);
        var profile = CreateProfile() with { AuthMethod = SshAuthMethod.PrivateKey };
        var credential = new CredentialLease(
            profile.CredentialRef!.Value,
            new PrivateKeyCredentialMaterial(rsa.ExportRSAPrivateKeyPem(), "secret-passphrase"),
            DateTimeOffset.UtcNow);
        var factory = new SshNetConnectionInfoFactory();

        var result = factory.Create(profile, profile.Endpoint, credential);

        Assert.False(result.Succeeded);
        Assert.Equal(SshErrorKind.Validation, result.Error?.Kind);
    }

    // ------------------------------------------------------------------
    // 端口转发生命周期：无活动实例、未知实例停止幂等、启动前校验与结构化错误
    // ------------------------------------------------------------------

    [Fact]
    public async Task PortForwardRuntimeListReturnsEmptyWhenNoInstances()
    {
        var runtime = CreatePortForwardRuntime();

        var result = await runtime.ListAsync(CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Value);
        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task PortForwardRuntimeStopIsIdempotentForUnknownInstance()
    {
        var runtime = CreatePortForwardRuntime();

        var result = await runtime.StopAsync(PortForwardInstanceId.New(), CancellationToken.None);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task PortForwardRuntimeStartFailsWhenProfileMissing()
    {
        var runtime = CreatePortForwardRuntime(new NullProfileRepository());
        var portForward = CreatePortForwardProfile(SshProfileId.New());
        var route = CreateDirectRoute(new SshEndpoint(new HostName("example.invalid"), 22));

        var result = await runtime.StartAsync(portForward, route, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(SshErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task PortForwardRuntimeStartFailsWhenProfileHasNoCredential()
    {
        var profile = CreateProfile() with { CredentialRef = null };
        var runtime = CreatePortForwardRuntime(new SingleProfileRepository(profile));
        var portForward = CreatePortForwardProfile(profile.Id);
        var route = CreateDirectRoute(profile.Endpoint);

        var result = await runtime.StartAsync(portForward, route, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(SshErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task PortForwardRuntimeStartFailsForJumpHostRouteWithoutJumpHosts()
    {
        var profile = CreateProfile();
        var runtime = CreatePortForwardRuntime(new SingleProfileRepository(profile));
        var portForward = CreatePortForwardProfile(profile.Id);
        var route = new ConnectionRoute(
            ConnectionRouteKind.JumpHost,
            profile.Endpoint,
            Array.Empty<JumpHostRoute>());

        var result = await runtime.StartAsync(portForward, route, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(SshErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task PortForwardRuntimeStartFailsWithStructuredErrorForUnreachableTarget()
    {
        var profile = CreateProfile();
        var runtime = CreatePortForwardRuntime(new SingleProfileRepository(profile));
        var portForward = CreatePortForwardProfile(profile.Id);
        var route = CreateDirectRoute(new SshEndpoint(new HostName("example.invalid"), 22));

        var result = await runtime.StartAsync(portForward, route, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.NotEqual(string.Empty, result.Error!.Summary);
    }

    // ------------------------------------------------------------------
    // SFTP 浏览错误边界：连接失败映射为结构化脱敏错误而非原始异常
    // ------------------------------------------------------------------

    [Fact]
    public async Task SftpBrowserListFailsWithStructuredErrorForUnreachableTarget()
    {
        var profile = CreateProfile();
        var browser = CreateSftpBrowser(profile);
        var route = CreateDirectRoute(new SshEndpoint(new HostName("example.invalid"), 22));

        var result = await browser.ListAsync(profile, route, new RemotePath("/srv"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.NotEqual(string.Empty, result.Error!.Summary);
    }

    [Fact]
    public async Task SftpBrowserDeleteFailsWithStructuredErrorForUnreachableTarget()
    {
        var profile = CreateProfile();
        var browser = CreateSftpBrowser(profile);
        var route = CreateDirectRoute(new SshEndpoint(new HostName("example.invalid"), 22));

        var result = await browser.DeleteAsync(profile, route, new RemotePath("/srv/tmp.txt"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.NotEqual(string.Empty, result.Error!.Summary);
    }

    // ------------------------------------------------------------------
    // 构造辅助
    // ------------------------------------------------------------------

    private static SshNetPortForwardRuntime CreatePortForwardRuntime(ISshProfileRepository? repository = null)
    {
        repository ??= new SingleProfileRepository(CreateProfile());
        return new SshNetPortForwardRuntime(repository, CreateConnector(repository));
    }

    private static SshNetSftpBrowser CreateSftpBrowser(SshProfile profile)
    {
        var repository = new SingleProfileRepository(profile);
        var connector = CreateConnector(repository);
        return new SshNetSftpBrowser(new SshNetSftpClientFactory(connector));
    }

    private static SshNetClientConnector CreateConnector(ISshProfileRepository repository)
    {
        return new SshNetClientConnector(
            repository,
            new StubCredentialResolver(),
            new SshNetConnectionInfoFactory(),
            new SshNetHostKeyVerifier(new NullHostKeyTrustStore()));
    }

    private static ConnectionRoute CreateDirectRoute(SshEndpoint target)
    {
        return new ConnectionRoute(ConnectionRouteKind.Direct, target, Array.Empty<JumpHostRoute>());
    }

    private static SshProfile CreateProfile()
    {
        return new SshProfile(
            SshProfileId.New(),
            "example",
            new SshEndpoint(new HostName("example.internal"), 22),
            "ops",
            SshAuthMethod.Password,
            CredentialRef.New(),
            Group: null,
            TerminalProfile: null);
    }

    private static PortForwardProfile CreatePortForwardProfile(SshProfileId profileId)
    {
        return new PortForwardProfile(
            Guid.NewGuid(),
            "local-forward",
            profileId,
            PortForwardKind.Local,
            new PortForwardEndpoint("127.0.0.1", 18080),
            new PortForwardEndpoint("127.0.0.1", 19090));
    }

    private sealed class StubCredentialResolver : ICredentialResolver
    {
        public Task<OperationResult<CredentialLease>> ResolveAsync(
            CredentialRef credentialRef,
            CancellationToken cancellationToken)
        {
            var lease = new CredentialLease(
                credentialRef,
                new PasswordCredentialMaterial("secret"),
                DateTimeOffset.UtcNow);

            return Task.FromResult(OperationResult<CredentialLease>.Success(lease));
        }
    }

    private sealed class NullHostKeyTrustStore : IHostKeyTrustStore
    {
        public Task<OperationResult<KnownHostEntry?>> FindAsync(
            HostName host,
            int port,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(OperationResult<KnownHostEntry?>.Success(null));
        }

        public Task<OperationResult<KnownHostEntry>> ConfirmAsync(HostKeyObservation observation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<OperationResult> SaveAsync(KnownHostEntry entry, CancellationToken cancellationToken)
        {
            return Task.FromResult(OperationResult.Success());
        }
    }

    private sealed class SingleProfileRepository : ISshProfileRepository
    {
        private readonly SshProfile _profile;

        public SingleProfileRepository(SshProfile profile)
        {
            _profile = profile;
        }

        public Task<OperationResult<SshProfile?>> GetAsync(SshProfileId id, CancellationToken cancellationToken)
        {
            return Task.FromResult(OperationResult<SshProfile?>.Success(_profile));
        }

        public Task<OperationResult<IReadOnlyList<SshProfile>>> ListAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<SshProfile> profiles = [_profile];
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

    private sealed class NullProfileRepository : ISshProfileRepository
    {
        public Task<OperationResult<SshProfile?>> GetAsync(SshProfileId id, CancellationToken cancellationToken)
        {
            return Task.FromResult(OperationResult<SshProfile?>.Success(null));
        }

        public Task<OperationResult<IReadOnlyList<SshProfile>>> ListAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<SshProfile> profiles = [];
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
}
