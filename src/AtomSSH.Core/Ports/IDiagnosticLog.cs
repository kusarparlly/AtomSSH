using AtomSSH.Core.Results;

namespace AtomSSH.Core.Ports;

public enum DiagnosticAction { Startup, TerminalConnection, TransferCompleted, TransferStopped }

public interface IDiagnosticLog
{
    Task<OperationResult> PrepareAsync(string? directory, CancellationToken token);
    Task<OperationResult> WriteAsync(DiagnosticAction action, Guid? operationId, SshErrorKind? error, CancellationToken token);
}
