using Avalonia.Media;

namespace AtomSSH.Desktop.Terminal;

internal static class TerminalFont
{
    private static readonly string[] PreferredFamilies = ["Consolas", "Menlo", "DejaVu Sans Mono", "Liberation Mono", "Courier New"];

    internal static string Resolve(string family)
    {
        var manager = FontManager.Current;
        bool IsFixed(FontFamily font) => manager.TryGetGlyphTypeface(new Typeface(font), out var face) && face.Metrics.IsFixedPitch;
        var installed = manager.SystemFonts;
        foreach (var candidate in PreferredFamilies.Prepend(family))
        {
            var match = installed.FirstOrDefault(f => string.Equals(f.Name, candidate, StringComparison.OrdinalIgnoreCase));
            if (match is not null && IsFixed(match)) return match.Name;
        }

        // A minimal desktop may have another fixed-pitch family, or only a system alias.
        return installed.FirstOrDefault(IsFixed)?.Name ?? "monospace";
    }
}
