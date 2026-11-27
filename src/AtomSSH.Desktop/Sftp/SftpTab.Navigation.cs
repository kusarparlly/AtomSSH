using AtomSSH.Core.ValueObjects;
using AtomUI.Desktop.Controls;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Button = AtomUI.Desktop.Controls.Button;
using MenuFlyout = AtomUI.Desktop.Controls.MenuFlyout;
using MenuItem = AtomUI.Desktop.Controls.MenuItem;
using TextBlock = Avalonia.Controls.TextBlock;

namespace AtomSSH.Desktop.Sftp;

internal enum FileSortColumn { Name, Size, Modified, Permissions }

public partial class SftpTab
{
    private readonly RecentDirectories _localHistory = null!;
    private readonly RecentDirectories _remoteHistory = null!;
    private FileSort _localSort;
    private FileSort _remoteSort;

    private readonly record struct FileSort(FileSortColumn Column, bool Descending)
    {
        internal FileSort Select(FileSortColumn column) =>
            new(column, column == Column ? !Descending : column is FileSortColumn.Size or FileSortColumn.Modified);
    }

    private void SortByColumn(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FileSortColumn column, Parent: Grid header }) return;
        if (header == LocalHeader)
        {
            _localSort = _localSort.Select(column);
            MarkSortedColumn(header, _localSort);
            SortLocal();
        }
        else
        {
            _remoteSort = _remoteSort.Select(column);
            MarkSortedColumn(header, _remoteSort);
            SortRemote();
        }
    }

    private static void MarkSortedColumn(Grid header, FileSort sort)
    {
        foreach (var button in header.Children.OfType<Button>())
        {
            var active = Equals(button.Tag, sort.Column);
            button.Classes.Set("ascending", active && !sort.Descending);
            button.Classes.Set("descending", active && sort.Descending);
        }
    }

    private async void PathKey(object? sender, KeyEventArgs e)
    {
        if (sender is not LineEdit input || e.Source is Button) return;
        if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.Alt)
        {
            e.Handled = true;
            ShowLocations(input);
        }
        else if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(input.Text))
        {
            e.Handled = true;
            await NavigateAsync(input, input.Text);
        }
    }

    private Task NavigateAsync(LineEdit input, string path) => RunAsync(token =>
    {
        if (input == LocalPathInput) return ReadLocalAsync(path, token);
        var directory = _remotePath.Value ?? _browser!.Home.Value;
        var resolved = path.StartsWith('/') ? path : $"{directory.TrimEnd('/')}/{path}";
        return ReadRemoteAsync(new RemotePath(resolved), token);
    });

    private void OpenPathMenu(object? sender, RoutedEventArgs e) =>
        ShowLocations(sender == LocalPathButton ? LocalPathInput : RemotePathInput);

    private void ShowLocations(LineEdit input)
    {
        var menu = (MenuFlyout)FlyoutBase.GetAttachedFlyout(input)!;
        if (menu.IsOpen) { menu.Hide(); return; }
        menu.Popup.Width = input.Bounds.Width;

        var remote = input == RemotePathInput;
        var history = remote ? _remoteHistory : _localHistory;
        var current = remote ? _remotePath.Value : _localPath;
        var used = new HashSet<string>(history.Comparer);
        var parents = new List<string>();
        if (current is not null)
        {
            used.Add(current);
            for (var path = ParentPath(current, remote); path is not null && used.Add(path); path = ParentPath(path, remote))
                parents.Add(path);
        }
        menu.Items.Clear();
        AddGroup("ParentLocations", parents);
        AddGroup("RecentLocations", history.Paths.Where(used.Add).ToArray());
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = TextFor("NoRecentLocations"), IsEnabled = false });
        menu.ShowAt(input);

        void AddGroup(string label, IReadOnlyList<string> paths)
        {
            if (paths.Count == 0) return;
            if (menu.Items.Count > 0) menu.Items.Add(new MenuSeparator());
            var heading = new MenuItem { Header = TextFor(label), IsEnabled = false, FontSize = 12, FontWeight = FontWeight.SemiBold };
            heading.Bind(ForegroundProperty, this.GetResourceObservable("SecondaryText"));
            menu.Items.Add(heading);
            foreach (var path in paths)
            {
                var item = new MenuItem
                {
                    Header = new TextBlock { Text = path, TextTrimming = TextTrimming.CharacterEllipsis }
                };
                AutomationProperties.SetName(item, path);
                AtomUI.Desktop.Controls.ToolTip.SetTip(item, path);
                item.Click += async (_, _) =>
                {
                    menu.Hide();
                    await NavigateAsync(input, path);
                };
                menu.Items.Add(item);
            }
        }
    }

    private static string? ParentPath(string path, bool remote)
    {
        if (!remote) return Path.GetDirectoryName(path);
        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0) return null;
        var slash = trimmed.LastIndexOf('/');
        return slash <= 0 ? "/" : trimmed[..slash];
    }
}
