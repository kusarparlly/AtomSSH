using CheckBox = AtomUI.Desktop.Controls.CheckBox;
using System.Text.Json;
using AtomSSH.Application.ImportExport;
using AtomSSH.Core.Credentials;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.ImportExport;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.ValueObjects;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AtomSSH.Desktop.Hosts;

public partial class ImportPane : UserControl
{
    private IOpenSshReader _reader = null!;
    private IHostKeyTrustStore _trust = null!;
    private ImportExportAppService _packages = null!;
    private HostLibraryViewModel _library = null!;
    private CancellationToken _token;
    internal Func<Task>? ApplySettings { get; set; }
    internal PackageReview PackageReviewer { get; set; } = null!;
    private sealed record HostRow(OpenSshHost Source, SshProfile? Previous);
    public ImportPane() => InitializeComponent();
    internal void Bind(IOpenSshReader reader, IHostKeyTrustStore trust, ImportExportAppService packages, HostLibraryViewModel library, CancellationToken token)
        => (_reader, _trust, _packages, _library, _token) = (reader, trust, packages, library, token);
    private static string T(string key) => (string)Avalonia.Application.Current!.Resources[key]!;
    internal void Open()
    {
        Clear();
        Credential.ItemsSource = _library.Credentials.Select(c => c.Name).ToArray();
        Credential.SelectedIndex = _library.Credentials.Count == 1 ? 0 : -1;
    }
    private void Clear() { Rows.Children.Clear(); Feedback.Text = null; Overwrite.IsChecked = false; Overwrite.IsVisible = false; }
    private void Cancel(object? sender, RoutedEventArgs e) => Clear();
    private async void Config(object? sender, RoutedEventArgs e) => await ReadAsync(false, false);
    private async void KnownHosts(object? sender, RoutedEventArgs e) => await ReadAsync(true, false);
    private async void Package(object? sender, RoutedEventArgs e) => await ReadAsync(false, true);
    private Task ReadAsync(bool keys, bool package) => Run(async () =>
    {
        var provider = TopLevel.GetTopLevel(this)!.StorageProvider;
        var ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var folder = !package && Directory.Exists(ssh) ? await provider.TryGetFolderFromPathAsync(ssh) : null;
        var picked = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = T(package ? "ImportPackage" : keys ? "ImportKnownHosts" : "ImportConfig"), SuggestedStartLocation = folder });
        if (picked.Count == 0) return;
        using var file = picked[0];
        await using var stream = await file.OpenReadAsync();
        Clear();
        if (package)
        {
            var parsed = await JsonSerializer.DeserializeAsync<ImportExportPackage>(stream, cancellationToken: _token);
            if (parsed?.Sections is null) { Feedback.Text = T("LoadError"); return; }
            var result = await PackageReviewer.PreviewAsync(parsed, _token);
            if (!result.Succeeded) { Feedback.Text = result.Error!.Summary; return; }
            foreach (var item in result.Value!.Items)
                Row($"{T(item.Previous is null ? "NewEntry" : "Conflict")} · {item.Section} · {item.Label}  {item.Warning}", item, item.Previous is null);
            return;
        }
        using var text = new StreamReader(stream);
        var data = _reader.Parse(await text.ReadToEndAsync(_token), keys, _library.AllHosts.Select(h => h.Endpoint).ToArray());
        foreach (var host in data.Hosts)
        {
            var old = _library.AllHosts.FirstOrDefault(h => string.Equals(h.Name, host.Alias, StringComparison.OrdinalIgnoreCase));
            Row($"{T(old is null ? "NewEntry" : "Conflict")} · {host.Alias} · {host.User}@{host.Address}:{host.Port}  {host.IdentityFile}  {host.JumpHost}", new HostRow(host, old), old is null);
        }
        foreach (var key in data.Keys)
        {
            var old = await _trust.FindAsync(key.Endpoint.Host, key.Endpoint.Port, _token);
            if (!old.Succeeded) { Feedback.Text = old.Error!.Summary; continue; }
            var seen = new HostKeyObservation(Guid.NewGuid(), key.Endpoint, key.Type, key.Fingerprint, old.Value);
            if (seen.Comparison == HostKeyComparison.Matches) continue;
            Row(DescribeKey(seen), seen, old.Value is null);
        }
        foreach (var omitted in data.Skipped) Rows.Children.Add(new TextBlock { Text = T("Skipped") + " · " + omitted });
    });
    private void Row(string label, object record, bool check) => Rows.Children.Add(new CheckBox { Content = label, Tag = record, IsChecked = check });
    private static string DescribeKey(HostKeyObservation key) =>
        T(key.Previous is null ? "NewEntry" : "Conflict") + " · " + HostKeyPrompt.Describe(key).Detail;
    private async void Commit(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        var selected = Rows.Children.OfType<CheckBox>().Where(box => box.IsChecked == true).ToArray();
        var selectedCredential = _library.Credentials.ElementAtOrDefault(Credential.SelectedIndex);
        if (selected.Any(box => box.Tag is HostRow) && selectedCredential is null) { Feedback.Text = T("SelectCredential"); return; }
        int completed = 0; var errors = new List<string>();
        await _library.LoadAsync(_token);
        foreach (var box in selected)
        {
            if (box.Tag is ConfigurationItem item)
            {
                var saved = await PackageReviewer.WriteReviewedAsync(item, _token);
                if (!saved.Succeeded) { errors.Add(saved.Error!.Summary); continue; }
                if (item.Section == "settings" && ApplySettings is not null) await ApplySettings();
            }
            else if (box.Tag is HostKeyObservation seen)
            {
                var saved = await _trust.ConfirmAsync(seen, _token);
                if (!saved.Succeeded)
                {
                    if (saved.Error!.HostKey is { } revised)
                    {
                        box.Tag = revised;
                        box.Content = DescribeKey(revised);
                        box.IsChecked = false;
                    }
                    errors.Add(saved.Error.Summary);
                    continue;
                }
            }
            else if (box.Tag is HostRow row)
            {
                var source = row.Source;
                var current = _library.AllHosts.FirstOrDefault(h => string.Equals(h.Name, source.Alias, StringComparison.OrdinalIgnoreCase));
                if (current != row.Previous) { errors.Add(source.Alias + " · " + T("Conflict")); continue; }
                var credential = _library.Credentials.FirstOrDefault(c => c.Ref == selectedCredential?.Ref);
                if (credential is null || !Enum.TryParse<SshAuthMethod>(credential.Kind.ToString(), out var method)) { errors.Add(T("SelectCredential")); continue; }
                var jump = source.JumpHost is null or "none" ? null : _library.AllHosts.FirstOrDefault(h => h.Name == source.JumpHost);
                if (source.JumpHost is not null and not "none" && jump is null) { errors.Add(source.Alias + " · " + T("JumpHost") + " " + source.JumpHost); continue; }
                var draft = new SshProfile(current?.Id ?? SshProfileId.New(), source.Alias, new(new HostName(source.Address), source.Port), source.User,
                    method, credential.Ref, current?.Group, current?.TerminalProfile, jump?.Id, current?.Notes, current?.Tags);
                var saved = await _library.SaveAsync(draft, _token);
                if (!saved.Succeeded) { errors.Add(saved.Error!.Summary); continue; }
            }
            Rows.Children.Remove(box); completed++;
        }
        await _library.LoadAsync(_token);
        Feedback.Text = string.Join(Environment.NewLine, errors);
        this.ShowBatchResult(completed, errors.Count);
    });
    private async void Export(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        var result = await _packages.ExportAsync(_token);
        if (!result.Succeeded) { this.ShowResult(result.Error, T("Saved"), Feedback); return; }
        using var file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = T("ExportPackage"), SuggestedFileName = "atomssh.json" });
        if (file is null) return;
        await using (var output = await file.OpenWriteAsync())
        {
            if (output.CanSeek) output.SetLength(0);
            await JsonSerializer.SerializeAsync(output, result.Value, cancellationToken: _token);
        }
        this.ShowResult(null, T("Saved"), Feedback);
    });
    private async Task Run(Func<Task> action)
    {
        if (!IsEnabled || _token.IsCancellationRequested) return; IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Feedback.Text = T("LoadError");
            this.ShowMessage(Feedback.Text, AtomUI.Desktop.Controls.MessageType.Error);
        }
        finally { IsEnabled = true; }
    }
}
