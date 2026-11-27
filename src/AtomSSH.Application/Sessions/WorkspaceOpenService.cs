using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Sessions;

public enum WorkspacePurpose { Terminal, Sftp }
public enum WorkspaceOpenState { Opening, WaitingForInput, Ready, Disconnected }
public enum WorkspaceOpenAction { Create, Activate, Reconnect }
public sealed record WorkspaceOpenRequest(Guid TabId, SshProfileId ProfileId, WorkspaceOpenAction Action);

// A window owns this registry. Keys identify open workspaces, independently of SSH connection IDs.
public sealed class WorkspaceOpenService
{
    private sealed record Entry(Guid TabId, SshProfileId ProfileId, WorkspacePurpose Purpose)
    {
        public WorkspaceOpenState State { get; set; } = WorkspaceOpenState.Opening;
    }

    private readonly List<Entry> _entries = [];
    private readonly object _gate = new();

    public WorkspaceOpenRequest Open(SshProfileId profile, WorkspacePurpose purpose, bool independent = false)
    {
        lock (_gate)
        {
            if (!independent)
            {
                var matching = _entries.Where(entry => entry.ProfileId == profile && entry.Purpose == purpose);
                var entry = matching.FirstOrDefault(item => item.State == WorkspaceOpenState.Ready)
                    ?? matching.FirstOrDefault(item => item.State is WorkspaceOpenState.Opening or WorkspaceOpenState.WaitingForInput)
                    ?? matching.FirstOrDefault();
                if (entry is not null)
                {
                    if (entry.State != WorkspaceOpenState.Disconnected)
                        return new(entry.TabId, profile, WorkspaceOpenAction.Activate);
                    entry.State = WorkspaceOpenState.Opening;
                    return new(entry.TabId, profile, WorkspaceOpenAction.Reconnect);
                }
            }

            var created = new Entry(Guid.NewGuid(), profile, purpose);
            _entries.Add(created);
            return new(created.TabId, profile, WorkspaceOpenAction.Create);
        }
    }

    public IReadOnlyList<WorkspaceOpenRequest> OpenTerminals(IEnumerable<SshProfileId> selected) =>
        selected.Distinct().Select(id => Open(id, WorkspacePurpose.Terminal)).ToArray();

    public void Update(Guid tabId, WorkspaceOpenState state)
    {
        lock (_gate)
            if (_entries.Find(entry => entry.TabId == tabId) is { } entry) entry.State = state;
    }

    public void Close(Guid tabId)
    {
        lock (_gate) _entries.RemoveAll(entry => entry.TabId == tabId);
    }
}
