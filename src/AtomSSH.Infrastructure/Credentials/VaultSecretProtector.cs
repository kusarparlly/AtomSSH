using System.Security.Cryptography;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using Microsoft.Identity.Client.Extensions.Msal;
using PlatformStorage = Microsoft.Identity.Client.Extensions.Msal.Storage;

namespace AtomSSH.Infrastructure.Credentials;

internal sealed class VaultSecretProtector(string directory) : IDisposable
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private readonly string _directory = Path.GetFullPath(directory);

    private readonly object _gate = new();
    private string Descriptor => Path.Combine(_directory, "vault-key.id");
    private byte[]? _unlocked;
    private string? _unlockedDescriptor;
    private const int Iterations = 600000;
    private static bool IsWrapped(string? value) => value?.StartsWith("v2:", StringComparison.Ordinal) == true;
    private string? ReadDescriptor() => File.Exists(Descriptor) ? File.ReadAllText(Descriptor) : null;
    public bool Protected { get { lock (_gate) return IsWrapped(ReadDescriptor()); } }
    public bool Locked { get { lock (_gate) { var d = ReadDescriptor(); return IsWrapped(d) && (_unlocked is null || d != _unlockedDescriptor); } } }
    public void Dispose() => Lock();
    public void Lock()
    {
        lock (_gate)
        {
            if (_unlocked is not null) CryptographicOperations.ZeroMemory(_unlocked);
            _unlocked = null;
            _unlockedDescriptor = null;
        }
    }

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
    private static OperationResult Failed(string message) => OperationResult.Failure(new(SshErrorKind.Authentication, message));

    public OperationResult Unlock(string password)
    {
        lock (_gate)
        {
            var descriptor = ReadDescriptor();
            if (!IsWrapped(descriptor)) return OperationResult.Success();
            byte[]? derived = null;
            var key = new byte[KeySize];
            try
            {
                // v2:base64(salt | nonce | tag | encrypted data key)
                var blob = Convert.FromBase64String(descriptor![3..]);
                if (blob.Length != 16 + NonceSize + TagSize + KeySize) throw new CryptographicException();
                derived = Derive(password, blob[..16]);
                using var cipher = new AesGcm(derived, TagSize);
                cipher.Decrypt(blob.AsSpan(16, NonceSize), blob.AsSpan(16 + NonceSize + TagSize), blob.AsSpan(16 + NonceSize, TagSize), key);
                Lock();
                _unlocked = key.ToArray();
                _unlockedDescriptor = descriptor;
                return OperationResult.Success();
            }
            catch (Exception e) when (e is FormatException or CryptographicException) { return Failed("Could not unlock the keychain."); }
            finally { if (derived is not null) CryptographicOperations.ZeroMemory(derived); CryptographicOperations.ZeroMemory(key); }
        }
    }

    public OperationResult ChangePassword(string? password)
    {
        lock (_gate)
        {
            byte[]? key = null, derived = null;
            Directory.CreateDirectory(_directory);
            var temp = Descriptor + "." + Guid.NewGuid().ToString("N");
            try
            {
                using var writer = File.Open(Descriptor + ".change.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                var previous = ReadDescriptor();
                if (Locked) return Failed("Unlock the keychain first.");
                key = OpenKey(true);
                previous ??= ReadDescriptor();
                if (password is null)
                {
                    if (!IsWrapped(previous)) return OperationResult.Success();
                    var id = Guid.NewGuid();
                    var storage = StorageFor(id);
                    storage.WriteData(key);
                    var check = storage.ReadData();
                    try { if (!CryptographicOperations.FixedTimeEquals(key, check)) throw new CryptographicException(); }
                    finally { CryptographicOperations.ZeroMemory(check); }
                    File.WriteAllText(temp, id.ToString("N"));
                    File.Move(temp, Descriptor, true);
                    Lock();
                }
                else
                {
                    if (string.IsNullOrEmpty(password)) return Failed("Enter a keychain password.");
                    var blob = new byte[16 + NonceSize + TagSize + KeySize];
                    RandomNumberGenerator.Fill(blob.AsSpan(0, 16 + NonceSize));
                    derived = Derive(password, blob[..16]);
                    using var cipher = new AesGcm(derived, TagSize);
                    cipher.Encrypt(blob.AsSpan(16, NonceSize), key, blob.AsSpan(16 + NonceSize + TagSize), blob.AsSpan(16 + NonceSize, TagSize));
                    var descriptor = "v2:" + Convert.ToBase64String(blob);
                    File.WriteAllText(temp, descriptor);
                    var cleanup = Descriptor + ".retire";
                    if (Guid.TryParseExact(previous, "N", out _)) File.WriteAllText(cleanup, previous);
                    File.Move(temp, Descriptor, true);
                    RetirePreviousKey(descriptor);
                    Lock();
                    _unlocked = key.ToArray();
                    _unlockedDescriptor = descriptor;
                }
                return OperationResult.Success();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return Failed("Could not change keychain protection."); }
            finally { File.Delete(temp); if (key is not null) CryptographicOperations.ZeroMemory(key); if (derived is not null) CryptographicOperations.ZeroMemory(derived); }
        }
    }

    private void RetirePreviousKey(string descriptor)
    {
        var journal = Descriptor + ".retire";
        if (!File.Exists(journal)) return;
        var old = File.ReadAllText(journal);
        if (IsWrapped(descriptor) && Guid.TryParseExact(old, "N", out var id)) StorageFor(id).Clear();
        File.Delete(journal);
    }

    public void Reset()
    {
        lock (_gate)
        {
            var value = ReadDescriptor();
            if (value is not null) RetirePreviousKey(value);
            if (Guid.TryParseExact(value, "N", out var id)) StorageFor(id).Clear();
            File.Delete(Descriptor);
            Lock();
        }
    }

    public OperationResult<byte[]> Protect(byte[] plaintext, CredentialRef reference, CredentialKind kind) =>
        Transform(plaintext, reference, kind, encrypt: true);

    public OperationResult<byte[]> Unprotect(byte[] ciphertext, CredentialRef reference, CredentialKind kind) =>
        Transform(ciphertext, reference, kind, encrypt: false);

    private OperationResult<byte[]> Transform(byte[] input, CredentialRef reference, CredentialKind kind, bool encrypt)
    {
        byte[]? key = null;
        try
        {
            lock (_gate) key = OpenKey(allowCreation: encrypt);
            using var cipher = new AesGcm(key, TagSize);
            Span<byte> identity = stackalloc byte[17];
            reference.Value.TryWriteBytes(identity);
            identity[16] = checked((byte)kind);
            if (encrypt)
            {
                var envelope = new byte[NonceSize + TagSize + input.Length];
                var nonce = envelope.AsSpan(0, NonceSize);
                RandomNumberGenerator.Fill(nonce);
                cipher.Encrypt(nonce, input, envelope.AsSpan(NonceSize + TagSize),
                    envelope.AsSpan(NonceSize, TagSize), identity);
                return OperationResult<byte[]>.Success(envelope);
            }
            if (input.Length < NonceSize + TagSize)
                throw new CryptographicException();
            var plaintext = new byte[input.Length - NonceSize - TagSize];
            cipher.Decrypt(input.AsSpan(0, NonceSize), input.AsSpan(NonceSize + TagSize),
                input.AsSpan(NonceSize, TagSize), plaintext, identity);
            return OperationResult<byte[]>.Success(plaintext);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return OperationResult<byte[]>.Failure(new SshError(SshErrorKind.Configuration,
                "Could not access the credential using the system key store."));
        }
        finally
        {
            if (key is not null)
                CryptographicOperations.ZeroMemory(key);
        }
    }

    private byte[] OpenKey(bool allowCreation)
    {
        Directory.CreateDirectory(_directory);
        var descriptor = Path.Combine(_directory, "vault-key.id");
        if (!File.Exists(descriptor) && allowCreation)
            CreateKey(descriptor);
        var value = File.ReadAllText(descriptor);
        RetirePreviousKey(value);
        if (IsWrapped(value))
        {
            if (value != _unlockedDescriptor || _unlocked is null) throw new CryptographicException();
            return _unlocked.ToArray();
        }
        var id = Guid.ParseExact(value, "N");
        var key = StorageFor(id).ReadData();
        if (key.Length == KeySize)
            return key;
        CryptographicOperations.ZeroMemory(key);
        throw new CryptographicException("The vault key is unavailable.");
    }

    private void CreateKey(string descriptor)
    {
        // Each contender owns a distinct OS item. Publish its ID only after reading back the stored key.
        var id = Guid.NewGuid();
        var tempPath = descriptor + "." + id.ToString("N");
        var storage = StorageFor(id);
        var candidate = RandomNumberGenerator.GetBytes(KeySize);
        var published = false;
        try
        {
            storage.WriteData(candidate);
            var actual = storage.ReadData();
            try
            {
                if (!CryptographicOperations.FixedTimeEquals(candidate, actual))
                    throw new CryptographicException("The vault key could not be verified.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(actual);
            }
            File.WriteAllText(tempPath, id.ToString("N"));
            try
            {
                File.Move(tempPath, descriptor);
                published = true;
            }
            catch (IOException) when (File.Exists(descriptor))
            {
                // Another process published its key first. OpenKey reads the winning descriptor.
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(candidate);
            File.Delete(tempPath);
            if (!published)
                storage.Clear();
        }
    }

    private PlatformStorage StorageFor(Guid id)
    {
        var account = id.ToString("N");
        var properties = new StorageCreationPropertiesBuilder($"vault-{account}.key", _directory)
            .WithMacKeyChain("AtomSSH.Keychain", account)
            .WithLinuxKeyring("com.atomssh.keychain", "default", "AtomSSH",
                new KeyValuePair<string, string>("application", "AtomSSH"),
                new KeyValuePair<string, string>("vault", account))
            .Build();
        return PlatformStorage.Create(properties);
    }
}
