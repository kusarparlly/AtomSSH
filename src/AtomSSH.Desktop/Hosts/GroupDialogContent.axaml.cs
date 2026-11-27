using AtomSSH.Core.Profiles;
using AtomSSH.Core.Results;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Dialog = AtomUI.Desktop.Controls.Dialog;

namespace AtomSSH.Desktop.Hosts;

internal enum GroupAction { Create, Rename, Delete }

public partial class GroupDialogContent : UserControl
{
    private readonly Func<string, Task<OperationResult>>? _save;
    private bool _saving;
    internal bool NeedsRefresh { get; private set; }

    public GroupDialogContent() => InitializeComponent();

    internal GroupDialogContent(GroupAction action, SshProfileGroup? group, int members,
        Func<string, Task<OperationResult>> save) : this()
    {
        _save = save;
        var deleting = action == GroupAction.Delete;
        ErrorSlot.MinHeight = deleting ? 0 : 18;
        GroupNameInput.IsVisible = !deleting;
        Prompt.Text = deleting
            ? string.Format(T(members == 0 ? "GroupDeletePrompt" : "GroupNotEmpty"), group!.Name, members)
            : T("GroupName");
        GroupNameInput.Text = action == GroupAction.Rename ? group!.Name : "";
        ConfirmGroup.Content = T(action switch { GroupAction.Create => "CreateGroup", GroupAction.Rename => "Save", _ => "ConfirmDelete" });
        ConfirmGroup.IsDanger = deleting;
        ConfirmGroup.IsVisible = !deleting || members == 0;
        ConfirmGroup.IsEnabled = deleting || !string.IsNullOrWhiteSpace(GroupNameInput.Text);
        if (!ConfirmGroup.IsVisible) CancelGroup.Content = T("Close");
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!IsEffectivelyVisible) return;
            if (deleting) CancelGroup.Focus();
            else { GroupNameInput.Focus(); GroupNameInput.SelectAll(); }
        }, DispatcherPriority.Loaded);
        AddHandler(KeyDownEvent, OnDialogKey, RoutingStrategies.Tunnel);
    }

    private static string T(string key) => (string)Avalonia.Application.Current!.Resources[key]!;

    private void NameChanged(object? sender, TextChangedEventArgs e)
    {
        if (ConfirmGroup is null || !GroupNameInput.IsVisible) return;
        ConfirmGroup.IsEnabled = !string.IsNullOrWhiteSpace(GroupNameInput.Text);
        GroupError.IsVisible = false;
    }

    private async void OnDialogKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Cancel(this, e); }
        else if (e.Key == Key.Enter && GroupNameInput.IsKeyboardFocusWithin && ConfirmGroup.IsEnabled)
        {
            e.Handled = true;
            await SubmitAsync();
        }
    }

    private void Cancel(object? sender, RoutedEventArgs e)
    {
        if (!_saving && TemplatedParent is Dialog dialog) dialog.Done(false);
    }

    private async void Confirm(object? sender, RoutedEventArgs e) => await SubmitAsync();

    private async Task SubmitAsync()
    {
        if (_saving || _save is null || TemplatedParent is not Dialog dialog) return;
        _saving = true;
        IsEnabled = dialog.IsClosable = false;
        try
        {
            var result = await _save(GroupNameInput.Text?.Trim() ?? "");
            if (result.Succeeded) { dialog.Done(true); return; }
            NeedsRefresh |= result.Error!.Detail is "GroupChanged" or "GroupHasHosts";
            GroupError.Text = result.Error.Detail is "GroupNameUnavailable" or "GroupHasHosts" or "GroupChanged"
                ? T(result.Error.Detail) : result.Error.Summary;
            GroupError.IsVisible = true;
        }
        catch (OperationCanceledException) { dialog.Done(false); }
        finally { _saving = false; IsEnabled = dialog.IsClosable = true; }
    }
}
