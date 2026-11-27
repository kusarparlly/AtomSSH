using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Core.Credentials;

public sealed record CredentialMetadata(CredentialRef Ref, CredentialKind Kind, string Name, bool RequiresPassphrase = false, string? PublicFingerprint = null);

public sealed record CredentialLease(
    CredentialRef Ref,
    CredentialMaterial Material,
    DateTimeOffset AcquiredAt,
    Func<ValueTask>? ReleaseAsync = null) : IAsyncDisposable
{
    public CredentialKind Kind => Material.Kind;

    public override string ToString() => $"CredentialLease ({Ref.Value}, {Kind})";

    public ValueTask DisposeAsync()
    {
        return ReleaseAsync?.Invoke() ?? ValueTask.CompletedTask;
    }
}

public abstract record CredentialMaterial
{
    public abstract CredentialKind Kind { get; }

    public sealed override string ToString() => $"Credential material ({Kind})";
}

public sealed record PasswordCredentialMaterial(string Password) : CredentialMaterial
{
    public override CredentialKind Kind => CredentialKind.Password;
}

public sealed record PrivateKeyCredentialMaterial(string PrivateKeyPem, string? Passphrase) : CredentialMaterial
{
    // Remembering a phrase on an existing credential preserves the kind referenced by its profiles.
    public override CredentialKind Kind { get; } = string.IsNullOrEmpty(Passphrase)
        ? CredentialKind.PrivateKey
        : CredentialKind.PrivateKeyWithPassphrase;
}

public sealed record KeyboardInteractiveCredentialMaterial(
    IReadOnlyDictionary<string, string> Responses,
    string? DefaultResponse = null) : CredentialMaterial
{
    public override CredentialKind Kind => CredentialKind.KeyboardInteractive;
}

public sealed record AgentCredentialMaterial() : CredentialMaterial
{
    public override CredentialKind Kind => CredentialKind.Agent;
}

public enum CredentialKind
{
    Password,
    PrivateKey,
    PrivateKeyWithPassphrase,
    KeyboardInteractive,
    Agent
}

public sealed record PrivateKeyInfo(string Algorithm, string Fingerprint);
public interface IPrivateKeyInspector
{
    AtomSSH.Core.Results.OperationResult<PrivateKeyInfo> Inspect(string pem, string? passphrase);
}
public interface IPrivateKeyInteraction
{
    Task<PrivateKeyPassphrase?> RequestPassphraseAsync(string host, bool previousPhraseRejected, CancellationToken token);
}

public sealed record PrivateKeyPassphrase(string Value, bool Remember)
{
    public override string ToString() => nameof(PrivateKeyPassphrase);
}

public interface IPrivateKeyPassphraseStore
{
    Task<Results.OperationResult> RememberAsync(CredentialLease original, string passphrase, CancellationToken token);
}

// Background jobs report credentials or trust that need attention on their own page.
public sealed class BackgroundAuthentication : IDisposable
{
    private static readonly AsyncLocal<int> Depth = new();
    public static bool IsBackground => Depth.Value > 0;
    public BackgroundAuthentication() => Depth.Value++;
    public void Dispose() => Depth.Value--;
}
