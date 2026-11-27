using AtomSSH.Core.Credentials;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace AtomSSH.Session.Connections;

// SSH.NET calls this synchronous hook after key exchange, when the server offers the login method.
internal sealed class SshNetCredentialAuthentication(SshProfile profile, ICredentialResolver resolver,
    ISshNetConnectionInfoFactory factory, IPrivateKeyInteraction? interaction, IPrivateKeyPassphraseStore? store,
    bool background, CancellationToken attemptToken) : AuthenticationMethod(profile.UserName)
{
    public override string Name => profile.AuthMethod switch
    {
        SshAuthMethod.PrivateKey or SshAuthMethod.PrivateKeyWithPassphrase => "publickey",
        SshAuthMethod.KeyboardInteractive => "keyboard-interactive",
        SshAuthMethod.Password => "password",
        _ => throw new NotSupportedException("Unsupported SSH authentication method.")
    };

    public SshError? Failure { get; private set; }

    public override AuthenticationResult Authenticate(Renci.SshNet.Session session)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(attemptToken);
        void EndTransport(object? sender, EventArgs args)
        {
            // A socket event can already be in flight when the handlers are removed.
            try { lifetime.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        session.Disconnected += EndTransport;
        session.ErrorOccured += EndTransport;
        try { return AuthenticateAsync(session, lifetime.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) when (!attemptToken.IsCancellationRequested && lifetime.IsCancellationRequested)
        {
            throw Fail(new(SshErrorKind.Network, "The SSH connection closed during authentication.", IsRetryable: true));
        }
        finally
        {
            session.Disconnected -= EndTransport;
            session.ErrorOccured -= EndTransport;
        }
    }

    private async Task<AuthenticationResult> AuthenticateAsync(Renci.SshNet.Session session, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var scope = background && !BackgroundAuthentication.IsBackground ? new BackgroundAuthentication() : null;
        var resolved = await resolver.ResolveAsync(profile.CredentialRef!.Value, token).ConfigureAwait(false);
        if (!resolved.Succeeded) throw Fail(resolved.Error!);
        await using var lease = resolved.Value!;
        var method = factory.CreateAuthenticationMethod(profile, lease.Material);
        PrivateKeyPassphrase? entered = null;
        if (lease.Material is PrivateKeyCredentialMaterial key)
        {
            var rejected = !string.IsNullOrEmpty(key.Passphrase);
            while (method.Error is { RequiresPrivateKeyPassphrase: true } && !background && interaction is not null)
            {
                entered = await interaction.RequestPassphraseAsync(profile.Name, rejected, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (entered is null) throw Fail(new(SshErrorKind.Cancelled, "Private key prompt cancelled."));
                method = factory.CreateAuthenticationMethod(profile, key with { Passphrase = entered.Value });
                rejected = true;
            }
        }
        if (!method.Succeeded) throw Fail(method.Error!);
        var inner = method.Value!;
        try
        {
            if (entered is { Remember: true })
            {
                if (store is null) throw Fail(new(SshErrorKind.Configuration, "Keychain storage is unavailable."));
                var remembered = await store.RememberAsync(lease, entered.Value, token).ConfigureAwait(false);
                if (!remembered.Succeeded) throw Fail(remembered.Error!);
            }
            token.ThrowIfCancellationRequested();
            var result = inner.Authenticate(session);
            AllowedAuthentications = inner.AllowedAuthentications;
            return result;
        }
        finally
        {
            if (inner is PrivateKeyAuthenticationMethod keys)
                foreach (var keyFile in keys.KeyFiles.OfType<IDisposable>()) keyFile.Dispose();
            (inner as IDisposable)?.Dispose();
        }
    }

    private SshAuthenticationException Fail(SshError error)
    {
        Failure = error;
        return new SshAuthenticationException(error.Summary);
    }
}
