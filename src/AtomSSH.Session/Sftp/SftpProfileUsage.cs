using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Session.Sftp;

internal sealed class SftpProfileUsage
{
    private readonly Dictionary<SshProfileId, HashSet<Guid>> _browsers = [];
    private readonly object _gate = new();

    public bool Contains(SshProfileId id) { lock (_gate) return _browsers.ContainsKey(id); }

    public IReadOnlyList<Guid> GetIds(SshProfileId id)
    {
        lock (_gate) return _browsers.TryGetValue(id, out var browsers) ? browsers.ToArray() : [];
    }

    public IDisposable Acquire(SshProfileId id, Guid browserId)
    {
        lock (_gate)
        {
            if (!_browsers.TryGetValue(id, out var browsers)) _browsers[id] = browsers = [];
            if (!browsers.Add(browserId)) throw new InvalidOperationException("The SFTP browser is already registered.");
        }
        return new Lease(() =>
        {
            lock (_gate)
            {
                var browsers = _browsers[id];
                browsers.Remove(browserId);
                if (browsers.Count == 0) _browsers.Remove(id);
            }
        });
    }

    private sealed class Lease(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
