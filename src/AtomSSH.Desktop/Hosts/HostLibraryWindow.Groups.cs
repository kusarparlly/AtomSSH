using AtomSSH.Core.Profiles;
using Avalonia.Data.Converters;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AtomDialog = AtomUI.Desktop.Controls.Dialog;
using AtomUI.Desktop.Controls;
using Control = Avalonia.Controls.Control;

namespace AtomSSH.Desktop.Hosts;

internal sealed record GroupChoice(string Name, SshProfileGroup? Group)
{
    public bool CanManage => Group is not null;
}

public partial class HostLibraryWindow
{
    private bool _groupDialogOpen;
    private Control? _groupActionsAnchor;
    public static FuncValueConverter<SshProfileGroup, string> GroupActionsLabel { get; } =
        new(group => string.Format((string)Avalonia.Application.Current!.Resources["GroupActions"]!, group?.Name));

    private async void ShowGroupEditor(object? sender, RoutedEventArgs e) => await EditGroupAsync(GroupAction.Create, null);

    private void GroupFilterTapped(object? sender, TappedEventArgs e)
    {
        if (GroupActionsPanel.IsVisible || e.Source is not Avalonia.Visual source ||
            source.FindAncestorOfType<AtomUI.Desktop.Controls.Button>(includeSelf: true) is not null) return;
        if (source.FindAncestorOfType<Avalonia.Controls.ListBoxItem>(includeSelf: true) is not null)
            GroupFilterButton.Flyout?.Hide();
    }

    private void GroupFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.Source is AtomUI.Desktop.Controls.Button) return;
        GroupFilterButton.Flyout?.Hide();
        e.Handled = true;
    }

    private void GroupActionsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: GroupChoice { Group: { } group } } button) return;
        e.Handled = true;
        ShowGroupActions(button, group);
    }

    private void GroupContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var row = (e.Source as Control)?.FindAncestorOfType<Avalonia.Controls.ListBoxItem>(includeSelf: true);
        if (row?.DataContext is not GroupChoice { Group: { } group }) return;
        e.Handled = true;
        ShowGroupActions(row, group);
    }

    private void ShowGroupActions(Control anchor, SshProfileGroup group)
    {
        // A native group flyout has no overlay host for a nested AtomUI context menu.
        _groupActionsAnchor = anchor;
        GroupActionsPanel.DataContext = group;
        GroupActionsPanel.IsVisible = true;
        RenameGroupButton.Focus();
    }

    private void BackToGroups(object? sender, RoutedEventArgs e)
    {
        var anchor = _groupActionsAnchor;
        ResetGroupActions();
        anchor?.Focus();
    }

    private void GroupPickerClosed(object? sender, EventArgs e) => ResetGroupActions();

    private void ResetGroupActions()
    {
        _groupActionsAnchor = null;
        GroupActionsPanel.IsVisible = false;
        GroupActionsPanel.DataContext = null;
    }

    private async void RenameGroup(object? sender, RoutedEventArgs e)
    {
        if (GroupActionsPanel.DataContext is SshProfileGroup group) await EditGroupAsync(GroupAction.Rename, group);
    }

    private async void DeleteGroup(object? sender, RoutedEventArgs e)
    {
        if (GroupActionsPanel.DataContext is SshProfileGroup group) await EditGroupAsync(GroupAction.Delete, group);
    }

    private async Task EditGroupAsync(GroupAction action, SshProfileGroup? group)
    {
        if (_groupDialogOpen || _windowToken.IsCancellationRequested) return;
        GroupFilterButton.Flyout?.Hide();
        _groupDialogOpen = true;
        try
        {
            var createdId = Guid.NewGuid();
            var members = group is null ? 0 : _library.AllHosts.Count(p => p.Group?.Id == group.Id);
            var form = new GroupDialogContent(action, group, members, name => action switch
            {
                GroupAction.Create => _library.ChangeGroupAsync(new(name, createdId), false, _windowToken),
                GroupAction.Rename => _library.RenameGroupAsync(group!, name, _windowToken),
                _ => _library.ChangeGroupAsync(group!, true, _windowToken)
            });
            var result = await AtomDialog.ShowDialogModalAsync(form, null, new DialogOptions
            {
                Title = TextFor(action switch { GroupAction.Create => "NewGroup", GroupAction.Rename => "RenameGroup", _ => "DeleteGroup" }),
                DialogHostType = DialogHostType.Overlay, IsFooterVisible = false,
                IsResizable = false, IsMaximizable = false, IsMinimizable = false, IsClosable = true,
                HostWidth = 372, HostHeight = action == GroupAction.Delete ? 166 : 212,
                HorizontalStartupLocation = DialogHorizontalAnchor.Center, VerticalStartupLocation = DialogVerticalAnchor.Center
            }, this);
            if (_windowToken.IsCancellationRequested || (result is not true && !form.NeedsRefresh)) return;
            var refreshed = await _library.LoadAsync(_windowToken);
            if (!refreshed.Succeeded) { this.ShowResult(refreshed.Error, ""); return; }
            if (!await ReloadGroupsAsync(action == GroupAction.Create && result is true ? createdId : null)) return;
            if (_selected is { } selected && _library.FindHost(selected.Id) is { } updated)
            {
                _selected = updated;
                if (Details.IsVisible) DetailGroup.Text = updated.Group?.Name ?? TextFor("Ungrouped");
            }
            if (result is true) this.ShowResult(null, TextFor(action == GroupAction.Delete ? "Deleted" : "Saved"));
        }
        catch (OperationCanceledException) when (_windowToken.IsCancellationRequested) { }
        finally { _groupDialogOpen = false; }
    }
}
