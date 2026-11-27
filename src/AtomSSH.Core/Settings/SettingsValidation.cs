using AtomSSH.Core.Results;

namespace AtomSSH.Core.Settings;

public static class SettingsValidation
{
    public static OperationResult Validate(ApplicationSettings settings)
    {
        if (settings.VaultIdleMinutes < 1 || settings.TerminalFontSize is { } size && (size <= 0 || !double.IsFinite(size)) ||
            settings.TerminalFont is not null && string.IsNullOrWhiteSpace(settings.TerminalFont) || settings.ScrollbackLines < 0 ||
            settings.TerminalTheme is not (null or "Light" or "Dark") || settings.Language is not (null or "zh-CN" or "en-US"))
            return OperationResult.Failure(new(SshErrorKind.Validation, "Invalid language, terminal or idle-lock preference."));
        if (settings.MaxConcurrentTransfers < 1 || !Enum.IsDefined(settings.DefaultOverwritePolicy))
            return OperationResult.Failure(new SshError(SshErrorKind.Validation, "Transfer settings are invalid."));
        if (settings.ThemeName is not ("System" or "Light" or "Dark"))
        {
            return OperationResult.Failure(new SshError(
                SshErrorKind.Validation,
                "Unsupported application theme."));
        }

        if (!IsSupportedEncoding(settings.DefaultEncoding))
            return OperationResult.Failure(new(SshErrorKind.Validation, "Application default encoding is invalid."));

        if (settings.LogDirectory is { } path && !Path.IsPathFullyQualified(path))
            return OperationResult.Failure(new(SshErrorKind.Validation, "Select an absolute local log directory."));
        return OperationResult.Success();
    }

    public static bool IsSupportedEncoding(string? name)
    {
        if (name is null) return true;
        try
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            _ = System.Text.Encoding.GetEncoding(name);
            return true;
        }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
    }
}
