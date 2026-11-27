using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.Settings;
using AtomSSH.Infrastructure.Storage;

namespace AtomSSH.Infrastructure.Configuration;

public sealed class JsonApplicationSettingsRepository : IApplicationSettingsRepository
{
    private readonly JsonFileStore<ApplicationSettings> _store;

    public JsonApplicationSettingsRepository(AtomSshDataDirectory directory)
    {
        _store = new JsonFileStore<ApplicationSettings>(directory.SettingsFile);
    }

    public async Task<OperationResult<ApplicationSettings>> GetAsync(CancellationToken cancellationToken)
    {
        var result = await _store.ReadAsync(new ApplicationSettings("System", null, null), cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded) return result;
        var valid = SettingsValidation.Validate(result.Value!);
        return valid.Succeeded ? result : OperationResult<ApplicationSettings>.Failure(valid.Error!);
    }

    public Task<OperationResult> SaveAsync(ApplicationSettings settings, CancellationToken cancellationToken)
    {
        var valid = SettingsValidation.Validate(settings);
        return valid.Succeeded ? _store.WriteAsync(settings, cancellationToken) : Task.FromResult(valid);
    }
}
