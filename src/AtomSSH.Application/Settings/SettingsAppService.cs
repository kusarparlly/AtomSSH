using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.Settings;

namespace AtomSSH.Application.Settings;

public sealed class SettingsAppService
{
    private readonly IApplicationSettingsRepository _settings;
    private readonly ITransferTaskScheduler? _scheduler;
    private readonly IDiagnosticLog? _log;
    private readonly SemaphoreSlim _save = new(1);

    public SettingsAppService(IApplicationSettingsRepository settings, ITransferTaskScheduler? scheduler = null, IDiagnosticLog? log = null)
    {
        _log = log;
        _settings = settings;
        _scheduler = scheduler;
    }

    public Task<OperationResult<ApplicationSettings>> GetAsync(CancellationToken cancellationToken)
    {
        return _settings.GetAsync(cancellationToken);
    }

    public async Task<OperationResult> SaveAsync(ApplicationSettings settings, CancellationToken cancellationToken)
    {
        var valid = SettingsValidation.Validate(settings);
        if (!valid.Succeeded) return valid;
        if (_log is not null)
        {
            var prepared = await _log.PrepareAsync(settings.LogDirectory, cancellationToken).ConfigureAwait(false);
            if (!prepared.Succeeded) return prepared;
        }
        await _save.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var saved = await _settings.SaveAsync(settings, cancellationToken).ConfigureAwait(false);
            if (saved.Succeeded && _scheduler is not null)
                await _scheduler.SetConcurrencyAsync(settings.MaxConcurrentTransfers, CancellationToken.None).ConfigureAwait(false);
            return saved;
        }
        finally { _save.Release(); }
    }
}
