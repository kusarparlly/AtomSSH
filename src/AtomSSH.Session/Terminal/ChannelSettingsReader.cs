using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Session.Terminal;

internal sealed class ChannelSettingsReader(IApplicationSettingsRepository? settings, ISshProfileRepository? profiles)
{
    public async Task<OperationResult<TerminalChannelSettings>> ReadAsync(TerminalProfile? overrides,
        CancellationToken token, SshProfileId? refreshProfile = null)
    {
        if (refreshProfile is { } id && profiles is not null)
        {
            var latest = await profiles.GetAsync(id, token).ConfigureAwait(false);
            if (!latest.Succeeded) return OperationResult<TerminalChannelSettings>.Failure(latest.Error!);
            // A quick connection may have no saved host. Its original overrides still apply.
            if (latest.Value is { } saved) overrides = saved.TerminalProfile;
        }
        var valid = ProfileValidation.ValidateTerminal(overrides);
        if (!valid.Succeeded) return OperationResult<TerminalChannelSettings>.Failure(valid.Error!);
        var global = settings is null ? null : await settings.GetAsync(token).ConfigureAwait(false);
        return global?.Error is { } error ? OperationResult<TerminalChannelSettings>.Failure(error)
            : OperationResult<TerminalChannelSettings>.Success(TerminalChannelSettings.Resolve(overrides, global?.Value));
    }
}
