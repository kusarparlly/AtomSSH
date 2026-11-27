namespace AtomSSH.Core.Settings;

public sealed record ApplicationSettings(string ThemeName, string? DefaultEncoding, string? LogDirectory,
    AtomSSH.Core.Transfers.TransferOverwritePolicy DefaultOverwritePolicy = AtomSSH.Core.Transfers.TransferOverwritePolicy.Rename,
    int MaxConcurrentTransfers = 4, bool ConfirmEachSshConnection = false, string? Language = null, bool CopyOnSelect = false, int VaultIdleMinutes = 15,
    string? TerminalFont = null, double? TerminalFontSize = null, int? ScrollbackLines = null, string? TerminalTheme = null);
