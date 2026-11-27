using AtomSSH.Core.Credentials;
using AtomSSH.Core.Network;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using Renci.SshNet;

namespace AtomSSH.Session.Connections;

internal sealed class SshNetConnectionInfoFactory : ISshNetConnectionInfoFactory
{
    public OperationResult<ConnectionInfo> Create(SshProfile profile, ConnectionRoute route, CredentialLease credentialLease)
    {
        return Create(profile, route.Target, credentialLease, route.Proxy);
    }

    public OperationResult<ConnectionInfo> Create(
        SshProfile profile,
        SshEndpoint endpoint,
        CredentialLease credentialLease, ProxyProfile? proxy = null, string? proxyPassword = null)
    {
        var authenticationMethod = CreateAuthenticationMethod(profile, credentialLease.Material);
        if (!authenticationMethod.Succeeded || authenticationMethod.Value is null)
        {
            return OperationResult<ConnectionInfo>.Failure(authenticationMethod.Error!);
        }

        return OperationResult<ConnectionInfo>.Success(CreateTransport(profile, endpoint, proxy, proxyPassword, authenticationMethod.Value));
    }

    internal static ConnectionInfo CreateTransport(SshProfile profile, SshEndpoint endpoint, ProxyProfile? proxy,
        string? proxyPassword, AuthenticationMethod method) => proxy is not null
            ? new ConnectionInfo(endpoint.Host.Value, endpoint.Port, profile.UserName,
                proxy.Protocol == ProxyProtocol.Socks5 ? ProxyTypes.Socks5 : ProxyTypes.Http,
                proxy.Host, proxy.Port, proxy.UserName ?? "", proxyPassword ?? "", method)
            : new ConnectionInfo(
            endpoint.Host.Value,
            endpoint.Port,
            profile.UserName,
            method);

    public OperationResult<AuthenticationMethod> CreateAuthenticationMethod(
        SshProfile profile,
        CredentialMaterial material)
    {
        var compatibility = ValidateCredentialCompatibility(profile.AuthMethod, material);
        if (!compatibility.Succeeded)
        {
            return OperationResult<AuthenticationMethod>.Failure(compatibility.Error!);
        }

        return material switch
        {
            PasswordCredentialMaterial password => OperationResult<AuthenticationMethod>.Success(
                new PasswordAuthenticationMethod(profile.UserName, password.Password)),
            PrivateKeyCredentialMaterial privateKey => CreatePrivateKeyAuthentication(profile, privateKey),
            KeyboardInteractiveCredentialMaterial keyboardInteractive => OperationResult<AuthenticationMethod>.Success(
                CreateKeyboardInteractiveAuthentication(profile, keyboardInteractive)),
            AgentCredentialMaterial => OperationResult<AuthenticationMethod>.Failure(new SshError(
                SshErrorKind.Validation,
                "SSH agent authentication requires agent integration and is not enabled yet.")),
            _ => OperationResult<AuthenticationMethod>.Failure(new SshError(
                SshErrorKind.Validation,
                "Unsupported SSH credential material."))
        };
    }

    private static OperationResult ValidateCredentialCompatibility(
        SshAuthMethod authMethod,
        CredentialMaterial material)
    {
        return (authMethod, material) switch
        {
            (SshAuthMethod.Password, PasswordCredentialMaterial) => OperationResult.Success(),
            (SshAuthMethod.PrivateKey, PrivateKeyCredentialMaterial { Kind: CredentialKind.PrivateKey }) => OperationResult.Success(),
            (SshAuthMethod.PrivateKeyWithPassphrase, PrivateKeyCredentialMaterial privateKey)
                when privateKey.Kind == CredentialKind.PrivateKeyWithPassphrase => OperationResult.Success(),
            (SshAuthMethod.KeyboardInteractive, KeyboardInteractiveCredentialMaterial) => OperationResult.Success(),
            (SshAuthMethod.Agent, AgentCredentialMaterial) => OperationResult.Success(),
            _ => OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "SSH credential material does not match the profile authentication method.",
                $"authMethod={authMethod}; material={material.Kind}"))
        };
    }

    private static OperationResult<AuthenticationMethod> CreatePrivateKeyAuthentication(
        SshProfile profile,
        PrivateKeyCredentialMaterial material)
    {
        var key = PrivateKeyInspector.Open(material.PrivateKeyPem, material.Passphrase);
        return key.Succeeded
            ? OperationResult<AuthenticationMethod>.Success(new PrivateKeyAuthenticationMethod(profile.UserName, key.Value!))
            : OperationResult<AuthenticationMethod>.Failure(key.Error!);
    }

    private static KeyboardInteractiveAuthenticationMethod CreateKeyboardInteractiveAuthentication(
        SshProfile profile,
        KeyboardInteractiveCredentialMaterial material)
    {
        var authentication = new KeyboardInteractiveAuthenticationMethod(profile.UserName);
        authentication.AuthenticationPrompt += (_, args) =>
        {
            foreach (var prompt in args.Prompts)
            {
                if (material.Responses.TryGetValue(prompt.Request, out var response))
                {
                    prompt.Response = response;
                    continue;
                }

                if (material.DefaultResponse is not null)
                {
                    prompt.Response = material.DefaultResponse;
                }
            }
        };

        return authentication;
    }
}
