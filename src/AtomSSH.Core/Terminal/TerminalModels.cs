namespace AtomSSH.Core.Terminal;

public sealed record TerminalProfile(
    string? FontFamily = null,
    double? FontSize = null,
    TerminalThemeRef? Theme = null,
    TerminalScrollbackSettings? Scrollback = null,
    string? DefaultEncoding = null,
    TerminalSize? InitialSize = null);

public sealed record TerminalThemeRef(string Name);

public sealed record TerminalScrollbackSettings(int MaxLines);

public sealed record TerminalSize(int Columns, int Rows);

public sealed record SshSessionSnapshot(
    AtomSSH.Core.ValueObjects.SshSessionInstanceId Id,
    AtomSSH.Core.ValueObjects.SshProfileId ProfileId,
    SshSessionState State,
    string? Title = null,
    AtomSSH.Core.Results.SshError? LastError = null,
    AtomSSH.Core.Network.ConnectionRoute? Route = null,
    DateTimeOffset? StartedAt = null, string? ServerFingerprint = null, string? Encryption = null, string? KeyExchange = null);

public sealed record ConnectionHistoryEntry(Guid Attempt, Guid Profile, DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt, string Result);

public interface IConnectionHistory
{
    async Task EndAsync(Guid profile, Guid attempt)
    {
        var entries = await ListAsync(profile, CancellationToken.None).ConfigureAwait(false);
        if (entries.Value?.Find(entry => entry.Attempt == attempt) is { EndedAt: null } entry)
            await SaveAsync(entry with { EndedAt = DateTimeOffset.UtcNow, Result = "Disconnected" }, CancellationToken.None).ConfigureAwait(false);
    }

    Task<AtomSSH.Core.Results.OperationResult> SaveAsync(ConnectionHistoryEntry entry, CancellationToken token);
    Task<AtomSSH.Core.Results.OperationResult<List<ConnectionHistoryEntry>>> ListAsync(Guid profile, CancellationToken token);
}

public enum SshSessionState
{
    Connecting,
    Authenticating,
    VerifyingHostKey,
    Connected,
    Disconnecting,
    Disconnected,
    Failed
}
