using AtomSSH.Core.Settings;

namespace AtomSSH.Core.Terminal;

public enum TerminalSettingSource { BuiltIn, Global, Profile }

public sealed record TerminalSetting<T>(T Value, TerminalSettingSource Source);

public sealed record TerminalChannelSettings(
    TerminalSetting<string> Encoding,
    TerminalSetting<string> FontFamily,
    TerminalSetting<double> FontSize,
    TerminalSetting<string> Theme,
    TerminalSetting<int> ScrollbackLines)
{
    public static TerminalChannelSettings Resolve(TerminalProfile? profile, ApplicationSettings? global) => new(
        Choose(profile?.DefaultEncoding, global?.DefaultEncoding, "utf-8"),
        Choose(profile?.FontFamily, global?.TerminalFont, "monospace"),
        Choose(profile?.FontSize, global?.TerminalFontSize, 14d),
        Choose(SupportedTheme(profile?.Theme?.Name), SupportedTheme(global?.TerminalTheme), "Dark"),
        Choose(profile?.Scrollback?.MaxLines, global?.ScrollbackLines, 5000));

    private static string? SupportedTheme(string? name) => name?.ToLowerInvariant() switch
    {
        "light" => "Light", "dark" or "default" => "Dark", _ => null
    };

    private static TerminalSetting<string> Choose(string? profile, string? global, string fallback) =>
        !string.IsNullOrWhiteSpace(profile) ? new(profile, TerminalSettingSource.Profile) :
        !string.IsNullOrWhiteSpace(global) ? new(global, TerminalSettingSource.Global) : new(fallback, TerminalSettingSource.BuiltIn);

    private static TerminalSetting<T> Choose<T>(T? profile, T? global, T fallback) where T : struct =>
        profile.HasValue ? new(profile.Value, TerminalSettingSource.Profile) :
        global.HasValue ? new(global.Value, TerminalSettingSource.Global) : new(fallback, TerminalSettingSource.BuiltIn);
}
