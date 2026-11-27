using AtomSSH.Application.Credentials;
using AtomSSH.Application.Profiles;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using AtomUI.City.Mvvm;

namespace AtomSSH.Desktop.Hosts;

internal sealed class HostLibraryViewModel(ProfileAppService profiles, CredentialAppService keychain) : ViewModelBase
{
    private IReadOnlyList<SshProfile> _hosts = [];
    private IReadOnlyList<CredentialMetadata> _credentials = [];
    private IReadOnlyList<SshProfile> _visibleHosts = [];
    private string _search = "";
    private SshProfileId? _selectedHost;
    internal sealed class HostCard(SshProfile host, string probe, bool selected) : ViewModelBase
    {
        private bool _selected = selected;
        public SshProfile Host { get; } = host;
        public string Address => $"{Host.UserName}@{Host.Endpoint.Host.Value}:{Host.Endpoint.Port}";
        public string Probe { get; } = probe;
        public bool Selected { get => _selected; internal set => SetProperty(ref _selected, value); }
    }
    internal void Highlight(SshProfileId? id)
    {
        if (_selectedHost == id) return;
        _selectedHost = id;
        foreach (var card in Cards) card.Selected = card.Host.Id == id;
    }
    public IReadOnlyList<HostCard> Cards { get; private set; } = [];
    internal Func<SshProfileId, string>? ProbeSummary { get; set; }
    public Task<OperationResult<List<SshProfileGroup>>> GroupsAsync(CancellationToken token) => profiles.GroupsAsync(token);
    public Task<OperationResult> ChangeGroupAsync(SshProfileGroup group, bool delete, CancellationToken token) => profiles.ChangeGroupAsync(group, delete, token);
    public Task<OperationResult> RenameGroupAsync(SshProfileGroup group, string name, CancellationToken token) => profiles.RenameGroupAsync(group, name, token);
    public Task<OperationResult<IReadOnlyList<ProfileDeletionReview>>> ReviewDeletionAsync(SshProfileId[] hosts, CancellationToken token) =>
        profiles.ReviewDeletionAsync(hosts, token);
    public Task<IReadOnlyDictionary<SshProfileId, OperationResult>> DeleteConfirmedAsync(SshProfileId[] hosts, CancellationToken token) =>
        profiles.DeleteConfirmedAsync(hosts, token);
    public Task<OperationResult> DeleteAsync(SshProfileId host, CancellationToken token) => profiles.DeleteAsync(host, token);
    public IReadOnlyList<SshProfile> AllHosts => _hosts;

    public IReadOnlyList<SshProfile> VisibleHosts
    {
        get => _visibleHosts;
        private set
        {
            Cards = value.Select(host => new HostCard(host, ProbeSummary?.Invoke(host.Id) ?? "", host.Id == _selectedHost)).ToArray();
            SetProperty(ref _visibleHosts, value);
            OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Cards)));
        }
    }

    public IReadOnlyList<CredentialMetadata> Credentials
    {
        get => _credentials;
        private set => SetProperty(ref _credentials, value);
    }

    public string Search
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value))
                FilterHosts();
        }
    }

    public async Task<OperationResult> LoadAsync(CancellationToken token)
    {
        var hostResult = await profiles.ListAsync(token);
        if (!hostResult.Succeeded)
            return OperationResult.Failure(hostResult.Error!);
        var credentials = await RefreshCredentialsAsync(token);
        if (!credentials.Succeeded) return credentials;
        _hosts = hostResult.Value!;
        FilterHosts();
        return OperationResult.Success();
    }

    internal async Task<OperationResult> RefreshCredentialsAsync(CancellationToken token)
    {
        var result = await keychain.ListAsync(token);
        if (!result.Succeeded) return OperationResult.Failure(result.Error!);
        var entries = result.Value!.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (!Credentials.SequenceEqual(entries)) Credentials = entries;
        return OperationResult.Success();
    }

    public async Task<OperationResult> SaveAsync(SshProfile draft, CancellationToken token)
    {
        var saved = await profiles.SaveAsync(draft, token);
        if (saved.Succeeded)
        {
            _hosts = [.. _hosts.Where(host => host.Id != draft.Id), draft];
            FilterHosts();
        }
        return saved;
    }

    public async Task<OperationResult<CredentialMetadata>> CreatePasswordAsync(string name, string password, CancellationToken token)
    {
        var result = await keychain.CreatePasswordAsync(name, password, token);
        if (result.Succeeded)
            Credentials = Credentials.Append(result.Value!).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return result;
    }

    public SshProfile? FindHost(SshProfileId? id) => _hosts.FirstOrDefault(host => host.Id == id);

    private Func<SshProfile, bool>? _matches;
    internal void FilterStatus(Func<SshProfile, bool> matches)
    {
        _matches = matches;
        FilterHosts();
    }
    private SshProfileGroup? _group;
    public void FilterGroup(SshProfileGroup? group) { _group = group; FilterHosts(); }
    private void FilterHosts()
    {
        var query = Search.Trim();
        VisibleHosts = _hosts.Where(host => _matches?.Invoke(host) != false)
            .Where(host => _group is null || (_group.Id.HasValue ? host.Group?.Id == _group.Id : host.Group?.Name == _group.Name))
            .Where(host =>
            host.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            host.Endpoint.Host.Value.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            host.UserName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            host.Tags?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
            host.Notes?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
            .OrderBy(host => host.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
