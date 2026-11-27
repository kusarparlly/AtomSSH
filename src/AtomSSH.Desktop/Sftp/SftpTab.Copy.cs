using MenuItem = AtomUI.Desktop.Controls.MenuItem;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.Sftp;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtomSSH.Desktop.Sftp;

public partial class SftpTab
{
    private SftpItem? _copySource;
    private static readonly TransferOverwritePolicy[] CopyPolicies =
        [TransferOverwritePolicy.Rename, TransferOverwritePolicy.Overwrite, TransferOverwritePolicy.FailIfExists];

    private void RemoteMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: SftpItem file } row) return;
        var menu = FileMenu(true, file.Path.Value, file.Name);
        if (file.Kind == SftpItemKind.File)
        {
            var item = new MenuItem { Header = TextFor("CopyOtherHost") };
            item.Click += async (_, _) => await ShowCopyAsync(file);
            menu.Items.Add(item);
        }
        menu.Open(row);
        e.Handled = true;
    }

    private Task ShowCopyAsync(SftpItem source) => RunAsync(async token =>
    {
        var settings = await _settings.GetAsync(token);
        if (!settings.Succeeded) { Status(settings.Error!.Summary); return; }
        _copySource = source;
        SourceSummary.Text = $"{Profile.Name} · {source.Path.Value}";
        TargetHost.ItemsSource = _library.AllHosts.Where(host => host.Id != Profile.Id).ToArray();
        TargetHost.SelectedIndex = -1;
        TargetFolder.Text = "/";
        CopyPolicy.ItemsSource = new[] { TextFor("PolicyRename"), TextFor("PolicyOverwrite"), TextFor("PolicyFail") };
        CopyPolicy.SelectedIndex = Array.IndexOf(CopyPolicies, settings.Value!.DefaultOverwritePolicy);
        UpdateCopy(null, new RoutedEventArgs());
        CopyPanel.IsVisible = true;
        TargetHost.Focus();
    });

    private void UpdateCopy(object? sender, RoutedEventArgs e)
    {
        if (_copySource is null) return;
        var target = TargetHost.SelectedItem as SshProfile;
        var folder = TargetFolder.Text;
        var ready = target is not null && folder?.StartsWith('/') == true;
        SendCopy.IsEnabled = ready;
        TargetSummary.Text = ready ? $"{target!.Name} · {folder!.TrimEnd('/')}/{_copySource.Name}" : null;
    }

    private void DismissCopy(object? sender, RoutedEventArgs e)
    {
        CopyPanel.IsVisible = false;
        _copySource = null;
    }

    private async void CopyConfirmed(object? sender, RoutedEventArgs e)
    {
        if (_copySource is not { } file || TargetHost.SelectedItem is not SshProfile target ||
            TargetFolder.Text is not { } directory || !directory.StartsWith('/') || CopyPolicy.SelectedIndex < 0) return;
        var task = new RemoteCopyTask(TransferTaskId.New(), Profile.Id, target.Id, file.Path,
            new RemotePath($"{directory.TrimEnd('/')}/{file.Name}"), RemoteCopyMode.LocalRelay,
            CopyPolicies[CopyPolicy.SelectedIndex], DateTimeOffset.UtcNow, TransferStatus.Pending);
        await RunAsync(async token =>
        {
            CopyForm.IsEnabled = false;
            try
            {
                var accepted = await _transfers.CreateRemoteCopyAsync(task, token, _browser!.Route);
                this.ShowResult(accepted.Error, TextFor("Queued"));
                if (!accepted.Succeeded) { TargetSummary.Text = accepted.Error!.Summary; return; }
                SubmittedTasks.Add(task.Id);
                DismissCopy(null, e);
                Status(TextFor("Queued"));
            }
            finally { CopyForm.IsEnabled = true; }
        });
    }
}
