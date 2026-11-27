using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Text;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Results;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace AtomSSH.Session.Connections;

internal sealed class PrivateKeyInspector : IPrivateKeyInspector
{
    public OperationResult<PrivateKeyInfo> Inspect(string pem, string? passphrase)
    {
        var opened = Open(pem, passphrase);
        if (!opened.Succeeded) return OperationResult<PrivateKeyInfo>.Failure(opened.Error!);
        using var key = opened.Value!;
        var blob = key.HostKeyAlgorithms.First().Data;
        var nameLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(blob);
        var publicKeyType = Encoding.ASCII.GetString(blob, sizeof(int), nameLength);
        return OperationResult<PrivateKeyInfo>.Success(new(publicKeyType,
            "SHA256:" + Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('=')));
    }

    internal static OperationResult<PrivateKeyFile> Open(string pem, string? passphrase)
    {
        var bytes = Encoding.UTF8.GetBytes(pem);
        try
        {
            using var stream = new MemoryStream(bytes, false);
            return OperationResult<PrivateKeyFile>.Success(new PrivateKeyFile(stream, passphrase));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            var needsPhrase = e is SshPassPhraseNullOrEmptyException || IsEncryptedPkcs8(pem) ||
                !string.IsNullOrEmpty(passphrase) && RequiresPhraseWithoutPassword(bytes);
            return OperationResult<PrivateKeyFile>.Failure(new SshError(SshErrorKind.Authentication,
                needsPhrase ? "The private key requires a valid passphrase." : "SSH private key could not be loaded.")
                { RequiresPrivateKeyPassphrase = needsPhrase });
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    // SSH.NET can report the same PKCS#8 decryption error for an absent or incorrect phrase.
    private static bool IsEncryptedPkcs8(string pem)
    {
        if (!PemEncoding.TryFind(pem, out var fields) || pem.AsSpan(fields.Label) is not "ENCRYPTED PRIVATE KEY")
            return false;
        var reader = new AsnReader(Convert.FromBase64String(pem[fields.Base64Data]), AsnEncodingRules.BER);
        try
        {
            var envelope = reader.ReadSequence();
            var algorithm = envelope.ReadSequence();
            algorithm.ReadObjectIdentifier();
            if (algorithm.HasData) algorithm.ReadEncodedValue();
            algorithm.ThrowIfNotEmpty();
            return envelope.ReadOctetString().Length > 0 && !envelope.HasData && !reader.HasData;
        }
        catch (AsnContentException) { return false; }
    }

    private static bool RequiresPhraseWithoutPassword(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var key = new PrivateKeyFile(stream);
            return false;
        }
        catch (SshPassPhraseNullOrEmptyException) { return true; }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }
}
