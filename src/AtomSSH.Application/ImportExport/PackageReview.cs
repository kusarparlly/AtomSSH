using System.Text.Json;
using AtomSSH.Core.CommandSnippets;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.ImportExport;
using AtomSSH.Core.Network;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.Settings;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.ImportExport;

public sealed record ConfigurationItem(string Section, string Id, string Label, string Payload, string? Previous, string? Warning);
public sealed record ConfigurationReview(IReadOnlyList<ConfigurationItem> Items);

public sealed class PackageReview(ImportExportAppService packages, ICredentialStore credentials, AtomSSH.Application.Settings.SettingsAppService settings)
{
    private const string Settings = "settings", Hosts = "profiles", Network = "network-inventory",
        Commands = "command-snippets", Forwards = "port-forward-profiles";
    private sealed record Inventory(List<NetworkSpace> Spaces, List<NetworkNode> Nodes);
    internal sealed record Entry(string Section, string Id, string Label, object Value);
    private static OperationResult<T> Invalid<T>(string message) => OperationResult<T>.Failure(new(SshErrorKind.Validation, message));

    internal static List<Entry> Read(ImportExportPackage input)
    {
        if (input.Version != "1" || input.Sections is null) throw new FormatException("Unsupported configuration package.");
        List<Entry> entries = [];
        foreach (var (section, json) in input.Sections)
        {
            T Parse<T>() => JsonSerializer.Deserialize<T>(json) ?? throw new FormatException("Empty section: " + section);
            void Add(string id, string name, object item)
            {
                if (string.IsNullOrWhiteSpace(name)) throw new FormatException("Missing name in " + section);
                entries.Add(new(section, id, name, item));
            }
            switch (section)
            {
                case Hosts:
                    foreach (var h in Parse<List<SshProfile>>())
                    {
                        var valid = ProfileValidation.Validate(h);
                        if (!valid.Succeeded) throw new FormatException(valid.Error!.Summary);
                        Add(h.Id.Value.ToString(), h.Name, h);
                    }
                    break;
                case Settings:
                    var pref = Parse<ApplicationSettings>();
                    var settingsValid = SettingsValidation.Validate(pref);
                    if (!settingsValid.Succeeded) throw new FormatException(settingsValid.Error!.Summary);
                    Add("settings", "Settings", pref); break;
                case Network:
                    var inventory = Parse<Inventory>();
                    if (inventory.Spaces is null || inventory.Nodes is null) throw new FormatException("Incomplete network inventory.");
                    foreach (var space in inventory.Spaces) Add("space/" + space.Id, space.Name, space);
                    foreach (var node in inventory.Nodes)
                    {
                        if (node.Address is not { Port: >= 1 and <= 65535 } || string.IsNullOrWhiteSpace(node.Address.Host) || !Enum.IsDefined(node.Role))
                            throw new FormatException("Invalid network endpoint.");
                        Add("node/" + node.Id.Value, node.Name, node);
                    }
                    break;
                case Commands:
                    foreach (var command in Parse<List<CommandSnippet>>())
                    {
                        if (string.IsNullOrWhiteSpace(command.CommandText)) throw new FormatException("Empty command snippet.");
                        Add(command.Id.Value.ToString(), command.Name, command);
                    }
                    break;
                case Forwards:
                    foreach (var rule in Parse<List<PortForwardProfile>>())
                    {
                        static bool Valid(PortForwardEndpoint? endpoint) => endpoint is { Port: >= 1 and <= 65535 } && !string.IsNullOrWhiteSpace(endpoint.Host);
                        if (!Valid(rule.Local) || !Enum.IsDefined(rule.Kind) || !Enum.IsDefined(rule.Lifetime) ||
                            rule.StartWithApplication && rule.Lifetime != PortForwardLifetime.Persistent || rule.Kind != PortForwardKind.DynamicSocks && !Valid(rule.Remote))
                            throw new FormatException("Invalid port forwarding rule.");
                        Add(rule.Id.ToString(), rule.Name, rule);
                    }
                    break;
                default: throw new FormatException("Unknown configuration section: " + section);
            }
        }
        if (entries.GroupBy(e => (e.Section, e.Id)).Any(g => g.Count() != 1)) throw new FormatException("Duplicate configuration item.");
        return entries;
    }
    public async Task<OperationResult<ConfigurationReview>> PreviewAsync(ImportExportPackage input, CancellationToken token)
    {
        var local = await packages.ExportAsync(token).ConfigureAwait(false);
        if (!local.Succeeded) return OperationResult<ConfigurationReview>.Failure(local.Error!);
        var catalog = await credentials.ListAsync(token).ConfigureAwait(false);
        if (!catalog.Succeeded) return OperationResult<ConfigurationReview>.Failure(catalog.Error!);
        try
        {
            var previous = Read(local.Value!).ToDictionary(e => (e.Section, e.Id));
            var incoming = Read(input);
            var hostMap = previous.Values.Concat(incoming).Select(e => e.Value).OfType<SshProfile>().GroupBy(h => h.Id).ToDictionary(g => g.Key, g => g.Last());
            var spaces = previous.Values.Concat(incoming).Select(e => e.Value).OfType<NetworkSpace>().Select(s => s.Id).ToHashSet();
            List<ConfigurationItem> items = [];
            Dictionary<string, int> depths = [];
            foreach (var item in incoming.OrderBy(e => e.Value is NetworkNode ? 2 : e.Value is PortForwardProfile ? 1 : 0))
            {
                string? warning = null;
                switch (item.Value)
                {
                    case SshProfile host:
                        var visited = new HashSet<SshProfileId> { host.Id };
                        for (var next = host.JumpHostProfileId; next is { } id;)
                        {
                            if (!visited.Add(id) || !hostMap.TryGetValue(id, out var jump)) throw new FormatException("Invalid jump chain: " + host.Name);
                            next = jump.JumpHostProfileId;
                        }
                        depths[item.Id] = visited.Count;
                        if (!catalog.Value!.Any(c => c.Ref == host.CredentialRef && ProfileValidation.Accepts(host.AuthMethod, c.Kind)))
                            warning = "Missing credential";
                        break;
                    case NetworkNode n when !spaces.Contains(n.NetworkSpaceId) || n.ProfileId is { } h && !hostMap.ContainsKey(h):
                        throw new FormatException("Missing network node reference: " + n.Name);
                    case PortForwardProfile f when !hostMap.ContainsKey(f.ProfileId):
                        throw new FormatException("Missing forwarding host: " + f.Name);
                }
                previous.TryGetValue((item.Section, item.Id), out var old);
                items.Add(new(item.Section, item.Id, item.Label, JsonSerializer.Serialize(item.Value),
                    old is null ? null : JsonSerializer.Serialize(old.Value), warning));
            }
            return OperationResult<ConfigurationReview>.Success(new(items
                .OrderBy(row => row.Section == Hosts ? 0 : row.Section == Forwards || row.Id.StartsWith("node/") ? 2 : 1)
                .ThenBy(row => depths.GetValueOrDefault(row.Id)).ToArray()));
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or InvalidOperationException or NullReferenceException)
        { return Invalid<ConfigurationReview>("Invalid configuration package. " + ex.Message); }
    }
    public async Task<OperationResult> WriteReviewedAsync(ConfigurationItem item, CancellationToken token)
    {
        var single = item.Section switch
        {
            Network when item.Id.StartsWith("space/") => "{\"Spaces\":[" + item.Payload + "],\"Nodes\":[]}",
            Network => "{\"Spaces\":[],\"Nodes\":[" + item.Payload + "]}",
            Settings => item.Payload,
            _ => "[" + item.Payload + "]"
        };
        var package = new ImportExportPackage("1", DateTimeOffset.UtcNow, new Dictionary<string, string> { { item.Section, single } });
        var latest = await PreviewAsync(package, token).ConfigureAwait(false);
        if (!latest.Succeeded) return OperationResult.Failure(latest.Error!);
        var now = latest.Value!.Items.Single();
        if (now.Previous != item.Previous) return OperationResult.Failure(new(SshErrorKind.Validation, "Local item changed. Review again: " + item.Label));
        if (item.Section == Settings)
            return await settings.SaveAsync(JsonSerializer.Deserialize<ApplicationSettings>(item.Payload)!, token).ConfigureAwait(false);
        var saved = await packages.ImportAsync(package, new(ImportConflictResolution.Overwrite), token).ConfigureAwait(false);
        return saved.Succeeded && saved.Value!.ImportedSections == 1 ? OperationResult.Success() :
            OperationResult.Failure(saved.Error ?? new(SshErrorKind.Configuration, "Item was not written."));
    }
}
