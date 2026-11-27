using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.Profiles;

public sealed class ProfileReferenceCoordinator(IProfileReferencePeers? peers = null, ISshSessionRuntime? sessions = null,
    ISftpBrowser? browsers = null, IPortForwardRuntime? forwards = null)
{
    private readonly object _gate = new();
    private readonly HashSet<SshProfileId> _deleting = [];
    private readonly Dictionary<Guid, (SshProfileId Host, ProfileReference Reference)[]> _pending = [];

    internal OperationResult<IDisposable> BeginUse(params (SshProfileId Host, ProfileReference Reference)[] references)
    {
        var key = Guid.NewGuid();
        lock (_gate)
        {
            if (references.Any(reference => _deleting.Contains(reference.Host))) return Busy();
            _pending.Add(key, references);
        }
        var lease = new Lease(() => { lock (_gate) _pending.Remove(key); });
        // Publish first, then check for deletion. A deleter taking the gate after
        // this check will already see the pending, active or committed reference.
        var check = OperationResult.Success();
        if (peers is not null && references.Length > 0)
        {
            check = peers.Listen(ReadLocalAsync);
            if (check.Succeeded) check = peers.CheckAdmission(references.Select(row => row.Host).Distinct());
        }
        if (check.Succeeded) return OperationResult<IDisposable>.Success(lease);
        lease.Dispose();
        return OperationResult<IDisposable>.Failure(check.Error!);
    }

    internal OperationResult<IDisposable> BeginDelete(SshProfileId id)
    {
        lock (_gate)
        {
            if (!_deleting.Add(id)) return Busy();
            var held = peers?.BeginDelete(id);
            if (held is { Succeeded: false })
            {
                _deleting.Remove(id);
                return held;
            }
            return OperationResult<IDisposable>.Success(new Lease(() =>
            {
                try { held?.Value?.Dispose(); }
                finally { lock (_gate) _deleting.Remove(id); }
            }));
        }
    }

    internal async Task<OperationResult<HostProfileUse[]>> SnapshotAsync(SshProfileId[] ids, CancellationToken token)
    {
        var local = await ReadLocalAsync(ids, token).ConfigureAwait(false);
        if (!local.Succeeded || peers is null || ids.Length == 0) return local;
        var others = await peers.ReadOthersAsync(ids, token).ConfigureAwait(false);
        return others.Succeeded ? OperationResult<HostProfileUse[]>.Success([.. local.Value!, .. others.Value!]) : others;
    }

    private async Task<OperationResult<HostProfileUse[]>> ReadLocalAsync(SshProfileId[] ids, CancellationToken token)
    {
        var selected = ids.ToHashSet();
        List<HostProfileUse> uses;
        lock (_gate)
            uses = _pending.Values.SelectMany(rows => rows).Where(row => selected.Contains(row.Host))
                .Select(row => new HostProfileUse(row.Host, row.Reference)).ToList();
        if (browsers is not null)
            foreach (var host in selected)
                foreach (var id in browsers.GetActiveBrowserIds(host)) uses.Add(new(host, new(ProfileReferenceKind.SftpBrowser, id)));
        if (sessions is not null)
        {
            var result = await sessions.ListSnapshotsAsync(token).ConfigureAwait(false);
            if (!result.Succeeded) return OperationResult<HostProfileUse[]>.Failure(result.Error!);
            foreach (var session in result.Value!)
                if (selected.Contains(session.ProfileId) && session.State is not (SshSessionState.Disconnected or SshSessionState.Failed))
                    uses.Add(new(session.ProfileId, new(ProfileReferenceKind.SshSession, session.Id.Value, session.Title)));
        }
        if (forwards is not null)
        {
            var result = await forwards.ListAsync(token).ConfigureAwait(false);
            if (!result.Succeeded) return OperationResult<HostProfileUse[]>.Failure(result.Error!);
            foreach (var instance in result.Value!)
                if (selected.Contains(instance.ProfileId) && instance.State is PortForwardState.Starting or PortForwardState.Running or PortForwardState.Stopping)
                    uses.Add(new(instance.ProfileId, new(ProfileReferenceKind.ForwardInstance, instance.InstanceId.Value, instance.ActiveProfile?.Name)));
        }
        return OperationResult<HostProfileUse[]>.Success(uses.ToArray());
    }

    private static OperationResult<IDisposable> Busy() =>
        OperationResult<IDisposable>.Failure(ProfileReferenceErrors.Deleting);

    private sealed class Lease(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
