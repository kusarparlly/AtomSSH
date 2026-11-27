using AtomSSH.Core.Hosts;
using AtomSSH.Core.Ports;
using Avalonia.Threading;

namespace AtomSSH.Desktop.Hosts;

internal sealed class HostKeyInteraction : IHostKeyInteraction
{
    private sealed record Owner(HostLibraryWindow Window, CancellationToken Lifetime);
    private Owner? _owner;
    private readonly SemaphoreSlim _dialog = new(1);

    public void Attach(HostLibraryWindow window, CancellationToken lifetime)
    {
        var owner = new Owner(window, lifetime);
        Volatile.Write(ref _owner, owner);
        window.Closed += (_, _) => Interlocked.CompareExchange(ref _owner, null, owner);
    }

    public async Task<bool> ConfirmAsync(HostKeyObservation observation, CancellationToken token)
    {
        if (AtomSSH.Core.Credentials.BackgroundAuthentication.IsBackground) return false;
        var owner = Volatile.Read(ref _owner);
        if (owner is null) return false;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, owner.Lifetime);
        if (TabConnectionPrompt.Current is { } tab)
            return await Dispatcher.UIThread.InvokeAsync(() => tab.AskFingerprintAsync(observation, stop.Token));
        await _dialog.WaitAsync(stop.Token).ConfigureAwait(false);
        try
        {
            return await Dispatcher.UIThread.InvokeAsync(() => owner.Window.AskFingerprintAsync(observation, stop.Token));
        }
        finally { _dialog.Release(); }
    }
}
