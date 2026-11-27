using AtomSSH.Core.Results;
using AtomSSH.Desktop.Hosts;
using Avalonia.Controls;
using Message = AtomUI.Desktop.Controls.Message;
using MessageType = AtomUI.Desktop.Controls.MessageType;

namespace AtomSSH.Desktop;

internal static class OperationMessages
{
    internal static void ShowMessage(this Control source, string text, MessageType type)
    {
        if (TopLevel.GetTopLevel(source) is HostLibraryWindow window)
            window.Messages?.Show(new Message(text, type));
    }

    internal static void ShowResult(this Control source, SshError? error, string successText, TextBlock? inlineError = null)
    {
        if (inlineError is not null) inlineError.Text = error?.Summary;
        source.ShowMessage(error?.Summary ?? successText, error is null ? MessageType.Success : MessageType.Error);
    }

    internal static void ShowBatchResult(this Control source, int completed, int failed)
    {
        if (completed + failed == 0) return;
        var format = (string)Avalonia.Application.Current!.Resources["BatchResult"]!;
        var type = failed == 0 ? MessageType.Success : completed == 0 ? MessageType.Error : MessageType.Warning;
        source.ShowMessage(string.Format(format, completed, failed), type);
    }
}
