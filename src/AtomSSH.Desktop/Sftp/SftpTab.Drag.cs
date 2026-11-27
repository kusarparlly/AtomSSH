using AtomSSH.Core.Sftp;
using AtomSSH.Core.Transfers;
using AtomSSH.Core.ValueObjects;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtomSSH.Desktop.Sftp;

public partial class SftpTab
{
    private sealed record DragFile(SftpTab Owner, FileInfo? Local, SftpItem? Remote);
    private static readonly DataFormat<DragFile> FileFormat = DataFormat.CreateInProcessFormat<DragFile>("atomssh-sftp-file");
    private sealed record DragStart(PointerPressedEventArgs Press, Point Position, DragFile File);
    private DragStart? _dragStart;

    private void ConfigureDrag(ListBox pane)
    {
        DragDrop.SetAllowDrop(pane, true);
        pane.AddHandler(PointerPressedEvent, BeginDrag, RoutingStrategies.Tunnel);
        pane.AddHandler(PointerMovedEvent, MoveDrag, RoutingStrategies.Tunnel);
        pane.AddHandler(PointerReleasedEvent, (_, _) => _dragStart = null, RoutingStrategies.Tunnel);
        DragDrop.AddDragOverHandler(pane, DragOver);
        DragDrop.AddDropHandler(pane, DropFile);
    }

    private void BeginDrag(object? sender, PointerPressedEventArgs e)
    {
        _dragStart = null;
        if (e.Source is not Control row || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var item = row.DataContext switch
        {
            FileInfo local => new DragFile(this, local, null),
            SftpItem { Kind: SftpItemKind.File } remote => new DragFile(this, null, remote),
            _ => null
        };
        if (item is not null) _dragStart = new DragStart(e, e.GetPosition(this), item);
    }

    private async void MoveDrag(object? sender, PointerEventArgs e)
    {
        if (_dragStart is not { } start || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var delta = e.GetPosition(this) - start.Position;
        if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;
        _dragStart = null;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(FileFormat, start.File));
        await DragDrop.DoDragDropAsync(start.Press, data, DragDropEffects.Copy);
    }

    private DragFile? DropSource(object? pane, DragEventArgs e)
    {
        var source = e.DataTransfer.TryGetValue(FileFormat);
        if (source?.Owner != this || _lifetime.IsCancellationRequested) return null;
        return (pane == RemoteList && source.Local is not null) || (pane == LocalList && source.Remote is not null) ? source : null;
    }

    private void DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DropSource(sender, e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void DropFile(object? sender, DragEventArgs e)
    {
        var source = DropSource(sender, e);
        if (source is null) return;
        e.Handled = true;
        var target = (e.Source as Control)?.DataContext;
        if (source.Local is { } local)
        {
            var folder = target is SftpItem { Kind: SftpItemKind.Directory } directory ? directory.Path : _remotePath;
            await SubmitAsync(TransferDirection.Upload, local.FullName, new RemotePath($"{folder.Value.TrimEnd('/')}/{local.Name}"));
        }
        else
            await DownloadAsync(source.Remote!, target is DirectoryInfo directory ? directory.FullName : _localPath);
    }
}
