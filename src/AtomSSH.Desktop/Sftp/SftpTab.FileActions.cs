using ContextMenu = AtomUI.Desktop.Controls.ContextMenu;
using MenuItem = AtomUI.Desktop.Controls.MenuItem;
using AtomSSH.Core.Results;
using AtomSSH.Core.ValueObjects;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtomSSH.Desktop.Sftp;

public partial class SftpTab
{
    private enum FileAction { NewFolder, RenameFile, DeleteFile }
    private sealed record FileTarget(FileAction Action, bool Remote, string Parent, string Path);
    private FileTarget? _fileTarget;

    private void LocalMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: FileSystemInfo entry } row) return;
        FileMenu(false, entry.FullName, entry.Name).Open(row);
        e.Handled = true;
    }

    private ContextMenu FileMenu(bool remote, string path, string name)
    {
        var menu = new ContextMenu();
        var parent = remote ? _remotePath.Value : _localPath;
        foreach (var action in new[] { FileAction.RenameFile, FileAction.DeleteFile })
        {
            var item = new MenuItem { Header = TextFor(action.ToString()) };
            item.Click += (_, _) => BeginFileAction(new FileTarget(action, remote, parent, path), name);
            menu.Items.Add(item);
        }
        return menu;
    }

    private void NewLocalFolder(object? sender, RoutedEventArgs e) =>
        BeginFileAction(new FileTarget(FileAction.NewFolder, false, _localPath, _localPath), "");

    private void NewRemoteFolder(object? sender, RoutedEventArgs e) =>
        BeginFileAction(new FileTarget(FileAction.NewFolder, true, _remotePath.Value, _remotePath.Value), "");

    private void BeginFileAction(FileTarget target, string name)
    {
        _fileTarget = target;
        ActionTitle.Text = TextFor(target.Action.ToString());
        ActionTarget.Text = $"{(target.Remote ? Profile.Name : TextFor("LocalFiles"))} · {target.Path}";
        ActionError.Text = null;
        ActionName.IsVisible = target.Action != FileAction.DeleteFile;
        ActionName.Text = name;
        FileActionPanel.IsVisible = true;
        if (ActionName.IsVisible) ActionName.Focus(); else ConfirmActionButton.Focus();
    }

    private void CancelFileAction(object? sender, RoutedEventArgs e)
    {
        _fileTarget = null;
        FileActionPanel.IsVisible = false;
    }

    private async void ConfirmFileAction(object? sender, RoutedEventArgs e)
    {
        if (_fileTarget is not { } target) return;
        var name = ActionName.Text ?? "";
        if (target.Action != FileAction.DeleteFile && (string.IsNullOrWhiteSpace(name) || name is "." or ".." ||
            name.Contains('/') || name.Contains('\0') || (!target.Remote && name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)))
        {
            ActionError.Text = TextFor("InvalidFileName");
            return;
        }
        await RunAsync(async token =>
        {
            FileActionPanel.IsEnabled = false;
            try
            {
                if (target.Remote)
                {
                    var path = new RemotePath(target.Path);
                    var destination = new RemotePath($"{target.Parent.TrimEnd('/')}/{name}");
                    OperationResult result = target.Action switch
                    {
                        FileAction.NewFolder => await _browser!.CreateDirectoryAsync(destination, token),
                        FileAction.RenameFile => await _browser!.RenameAsync(path, destination, token),
                        _ => await _browser!.DeleteAsync(path, token)
                    };
                    if (!result.Succeeded)
                    {
                        ActionError.Text = result.Error!.Detail ?? result.Error.Summary;
                        this.ShowMessage(result.Error.Summary, AtomUI.Desktop.Controls.MessageType.Error);
                        return;
                    }
                    await ReadRemoteAsync(_remotePath, token);
                }
                else
                {
                    var exists = TextFor("AlreadyExists");
                    await Task.Run(() => ChangeLocal(target, name, exists), token);
                    await ReadLocalAsync(_localPath, token);
                }
                CancelFileAction(null, e);
                this.ShowResult(null, TextFor(target.Action == FileAction.DeleteFile ? "Deleted" : "OperationCompleted"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                ActionError.Text = ex.Message;
                this.ShowMessage(TextFor("FileActionFailed"), AtomUI.Desktop.Controls.MessageType.Error);
            }
            finally { FileActionPanel.IsEnabled = true; }
        });
    }

    private static void ChangeLocal(FileTarget target, string name, string existsMessage)
    {
        var destination = Path.Combine(target.Parent, name);
        switch (target.Action)
        {
            case FileAction.NewFolder:
                if (Directory.Exists(destination)) throw new IOException(existsMessage);
                Directory.CreateDirectory(destination);
                break;
            case FileAction.RenameFile:
                if (Directory.Exists(target.Path)) Directory.Move(target.Path, destination);
                else File.Move(target.Path, destination);
                break;
            case FileAction.DeleteFile:
                if (Directory.Exists(target.Path)) Directory.Delete(target.Path, recursive: false);
                else File.Delete(target.Path);
                break;
        }
    }
}
