using AtomSSH.Core.Credentials;
using AtomSSH.Core.Results;

namespace AtomSSH.Core.Profiles;

public static class ProfileValidation
{
    public static OperationResult Validate(SshProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Name))
            return Invalid(nameof(profile.Name), "SSH profile name is required.");
        if (profile.Group is { } group && string.IsNullOrWhiteSpace(group.Name))
            return Invalid(nameof(profile.Group), "Host group name is required.");
        if (string.IsNullOrWhiteSpace(profile.Endpoint?.Host.Value))
            return Invalid(nameof(SshEndpoint.Host), "SSH profile host is required.");
        if (profile.Endpoint.Port is < 1 or > 65535)
            return Invalid(nameof(SshEndpoint.Port), "SSH profile port must be between 1 and 65535.");
        if (string.IsNullOrWhiteSpace(profile.UserName))
            return Invalid(nameof(profile.UserName), "SSH profile user name is required.");
        if (!Enum.IsDefined(profile.AuthMethod) || profile.AuthMethod == SshAuthMethod.Agent)
            return Invalid(nameof(profile.AuthMethod), "Unsupported SSH authentication method (including agent).");
        if (profile.CredentialRef is null)
            return Invalid(nameof(profile.CredentialRef), "Select a keychain credential.");
        if (profile.JumpHostProfileId == profile.Id)
            return Invalid(nameof(profile.JumpHostProfileId), "SSH profile cannot use itself as a jump host.");
        return ValidateTerminal(profile.TerminalProfile);
    }

    public static OperationResult ValidateTerminal(Terminal.TerminalProfile? terminal)
    {
        if (terminal is not null &&
            (terminal.FontSize is { } size && (!double.IsFinite(size) || size <= 0) ||
             terminal.InitialSize is { Columns: <= 0 } or { Rows: <= 0 } || terminal.Scrollback?.MaxLines < 0 ||
             !Settings.SettingsValidation.IsSupportedEncoding(terminal.DefaultEncoding)))
            return Invalid(nameof(SshProfile.TerminalProfile), "Invalid terminal encoding, font size, scrollback or dimensions.");
        return OperationResult.Success();
    }

    public static bool Accepts(SshAuthMethod method, CredentialKind kind) => (method, kind) switch
    {
        (SshAuthMethod.Password, CredentialKind.Password) => true,
        (SshAuthMethod.PrivateKey, CredentialKind.PrivateKey) => true,
        (SshAuthMethod.PrivateKeyWithPassphrase, CredentialKind.PrivateKeyWithPassphrase) => true,
        (SshAuthMethod.KeyboardInteractive, CredentialKind.KeyboardInteractive) => true,
        _ => false
    };

    public static OperationResult Invalid(string field, string message) =>
        OperationResult.Failure(new SshError(SshErrorKind.Validation, message, field));
}
