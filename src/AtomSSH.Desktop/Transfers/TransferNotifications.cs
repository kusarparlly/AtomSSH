using AtomSSH.Core.Ports;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using AtomUI.City.EventBus;
using AtomUI.City.State;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;

namespace AtomSSH.Desktop.Transfers;

internal sealed record TransferChanged(TransferTaskId TaskId);

internal sealed class TransferNotifications(IEventPublisher events, ILogger<TransferNotifications> logger, IApplicationStateWriterFactory writers, IDiagnosticLog diagnostics) : ITransferProgressObserver
{
    internal const string Owner = "AtomSSH.Transfer";
    internal static readonly StateKey<ImmutableDictionary<TransferTaskId, TransferStatus>> Statuses = new("AtomSSH.Transfer.Statuses");
    private readonly IApplicationStateWriter _writer = writers.CreateWriter(StateWriteAuthority.Module(Owner));
    public async ValueTask OnSavedAsync(TransferProgress progress)
    {
        try
        {
            if (progress.Status is TransferStatus.Succeeded or TransferStatus.Failed or TransferStatus.Cancelled or TransferStatus.Interrupted)
                await diagnostics.WriteAsync(progress.Status == TransferStatus.Succeeded ? DiagnosticAction.TransferCompleted : DiagnosticAction.TransferStopped,
                    progress.TaskId.Value, progress.LastError?.Kind, CancellationToken.None).ConfigureAwait(false);
            _writer.Update(Statuses, states => states.SetItem(progress.TaskId, progress.Status));
            var posted = await events.PostAsync(new TransferChanged(progress.TaskId)).ConfigureAwait(false);
            if (!posted.Accepted) logger.LogDebug("Transfer update notification was declined.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not notify the desktop of a saved transfer update.");
        }
    }
}
