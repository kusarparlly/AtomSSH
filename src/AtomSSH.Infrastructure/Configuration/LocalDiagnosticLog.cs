using System.Text;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;

namespace AtomSSH.Infrastructure.Configuration;

internal sealed class LocalDiagnosticLog(AtomSshDataDirectory data, IApplicationSettingsRepository settings) : IDiagnosticLog
{
    private readonly SemaphoreSlim _gate = new(1);

    public Task<OperationResult> PrepareAsync(string? directory, CancellationToken token) =>
        AppendAsync(directory, string.Empty, token);

    public async Task<OperationResult> WriteAsync(DiagnosticAction action, Guid? operationId, SshErrorKind? error, CancellationToken token)
    {
        var current = await settings.GetAsync(token).ConfigureAwait(false);
        if (!current.Succeeded) return OperationResult.Failure(current.Error!);
        var line = $"{DateTimeOffset.UtcNow:O} {action} {operationId:N} {error?.ToString() ?? "OK"}{Environment.NewLine}";
        return await AppendAsync(current.Value!.LogDirectory, line, token).ConfigureAwait(false);
    }

    private async Task<OperationResult> AppendAsync(string? directory, string line, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var root = directory ?? data.LogsDirectory;
            Directory.CreateDirectory(root);
            var file = Path.Combine(root, $"atomssh-{DateTime.UtcNow:yyyy-MM-dd}-{Environment.ProcessId}.log");
            await File.AppendAllTextAsync(file, line, Encoding.UTF8, token).ConfigureAwait(false);
            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return OperationResult.Failure(new(SshErrorKind.Configuration, "The configured log directory is not writable."));
        }
        finally { _gate.Release(); }
    }
}
