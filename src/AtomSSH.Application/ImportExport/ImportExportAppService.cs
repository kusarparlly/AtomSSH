using System.Text.Json;
using AtomSSH.Application.Profiles;
using AtomSSH.Core.ImportExport;
using AtomSSH.Core.Network;
using AtomSSH.Core.Ports;
using AtomSSH.Core.PortForwarding;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Application.ImportExport;

public sealed class ImportExportAppService(IImportExportService importExport, ISshProfileRepository profiles, ProfileReferenceCoordinator references)
{
    public Task<OperationResult<ImportExportPackage>> ExportAsync(CancellationToken cancellationToken)
    {
        return importExport.ExportAsync(cancellationToken);
    }

    public Task<OperationResult<IReadOnlyList<ImportConflict>>> PreviewImportAsync(
        ImportExportPackage package,
        CancellationToken cancellationToken)
    {
        return importExport.PreviewImportAsync(package, cancellationToken);
    }

    public async Task<OperationResult<ImportResult>> ImportAsync(
        ImportExportPackage package,
        ImportOptions options,
        CancellationToken cancellationToken)
    {
        List<PackageReview.Entry> entries;
        try
        {
            package = package with { Sections = new Dictionary<string, string>(package.Sections) };
            entries = PackageReview.Read(package);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or InvalidOperationException or NullReferenceException)
        {
            return OperationResult<ImportResult>.Failure(new(SshErrorKind.Validation, "Invalid configuration package. " + ex.Message));
        }

        List<(SshProfileId Host, ProfileReference Reference)> uses = [];
        var provided = new HashSet<SshProfileId>();
        foreach (var entry in entries)
        {
            switch (entry.Value)
            {
                case SshProfile host:
                    provided.Add(host.Id);
                    if (host.JumpHostProfileId is { } jump)
                        uses.Add((jump, new(ProfileReferenceKind.JumpHost, host.Id.Value, host.Name)));
                    break;
                case NetworkNode { ProfileId: { } target } node:
                    uses.Add((target, new(ProfileReferenceKind.NetworkNode, node.Id.Value, node.Name)));
                    break;
                case PortForwardProfile rule:
                    uses.Add((rule.ProfileId, new(ProfileReferenceKind.ForwardRule, rule.Id, rule.Name)));
                    break;
            }
        }
        if (uses.Count == 0) return await importExport.ImportAsync(package, options, cancellationToken).ConfigureAwait(false);
        if (options.ConflictResolution == ImportConflictResolution.FailOnConflict)
        {
            var conflicts = await importExport.PreviewImportAsync(package, cancellationToken).ConfigureAwait(false);
            if (!conflicts.Succeeded) return OperationResult<ImportResult>.Failure(conflicts.Error!);
            if (conflicts.Value!.Count > 0) return OperationResult<ImportResult>.Success(new(conflicts.Value, 0));
        }
        var admission = references.BeginUse(uses.ToArray());
        if (!admission.Succeeded) return OperationResult<ImportResult>.Failure(admission.Error!);
        using var pending = admission.Value;
        var saved = await profiles.ListAsync(cancellationToken).ConfigureAwait(false);
        if (!saved.Succeeded) return OperationResult<ImportResult>.Failure(saved.Error!);
        provided.UnionWith(saved.Value!.Select(host => host.Id));
        var missing = uses.Select(use => use.Host).Distinct().Where(id => !provided.Contains(id)).ToArray();
        if (missing.Length > 0)
            return OperationResult<ImportResult>.Failure(new(SshErrorKind.Validation, "Configuration references a missing host.",
                string.Join(", ", missing.Select(id => id.Value))));
        return await importExport.ImportAsync(package, options, cancellationToken).ConfigureAwait(false);
    }
}
