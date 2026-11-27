using AtomSSH.Core.Profiles;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Desktop.Sftp;

internal sealed class SftpDirectoryHistory
{
    internal RecentDirectories Local { get; } = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<(SshProfileId, SshEndpoint, string), RecentDirectories> _remote = [];

    internal RecentDirectories ForHost(SshProfile profile)
    {
        var key = (profile.Id, profile.Endpoint, profile.UserName);
        if (!_remote.TryGetValue(key, out var history))
            _remote.Add(key, history = new RecentDirectories(StringComparer.Ordinal));
        return history;
    }
}

internal sealed class RecentDirectories(StringComparer comparer)
{
    private const int Limit = 12;
    private readonly List<string> _paths = [];
    internal StringComparer Comparer => comparer;
    internal IReadOnlyList<string> Paths => _paths;

    internal void Visit(string path)
    {
        _paths.RemoveAll(previous => comparer.Equals(previous, path));
        _paths.Insert(0, path);
        if (_paths.Count > Limit) _paths.RemoveAt(Limit);
    }
}
