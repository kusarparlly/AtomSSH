using AtomSSH.Application.Sessions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AtomSSH.Desktop.Terminal;
using Button = AtomUI.Desktop.Controls.Button;

namespace AtomSSH.Desktop.Hosts;

// The outlet follows one connecting tab through route selection, all jump hosts and authentication.
internal static class TabConnectionPrompt
{
    private sealed class Attempt(TerminalTab tab) { public TerminalTab? Tab = tab; }
    private static readonly AsyncLocal<Attempt?> Owner = new();
    internal static TerminalTab? Current => Owner.Value is { } attempt ? Volatile.Read(ref attempt.Tab) : null;

    internal static async Task<T> RunAsync<T>(TerminalTab tab, Func<Task<T>> connect)
    {
        var previous = Owner.Value;
        var attempt = new Attempt(tab);
        Owner.Value = attempt;
        try { return await connect(); }
        finally
        {
            // Transport workers may outlive the UI that opened them.
            Volatile.Write(ref attempt.Tab, null);
            Owner.Value = previous;
        }
    }

    internal static async Task<T> ShowAsync<T>(TerminalTab tab, Control body, Button accept, Button cancel,
        Func<T> answer, T cancelled, CancellationToken token, InputElement? focus = null)
    {
        token.ThrowIfCancellationRequested();
        var outlet = tab.ConnectionPrompt;
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Accept(object? sender, RoutedEventArgs e) => completion.TrySetResult(answer());
        void Cancel(object? sender, RoutedEventArgs e) => completion.TrySetResult(cancelled);
        void HandleKey(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) e.Handled = completion.TrySetResult(cancelled);
            if (e.Key == Key.Enter && e.Source == focus && accept.IsEnabled) e.Handled = completion.TrySetResult(answer());
        }
        accept.Click += Accept;
        cancel.Click += Cancel;
        body.AddHandler(InputElement.KeyDownEvent, HandleKey, RoutingStrategies.Bubble);
        try
        {
            outlet.Child = body;
            outlet.IsVisible = true;
            tab.OpenStateChanged?.Invoke(WorkspaceOpenState.WaitingForInput);
            if (outlet.IsEffectivelyVisible && TopLevel.GetTopLevel(outlet) is not null) focus?.Focus();
            return await completion.Task.WaitAsync(token);
        }
        finally
        {
            accept.Click -= Accept;
            cancel.Click -= Cancel;
            body.RemoveHandler(InputElement.KeyDownEvent, HandleKey);
            outlet.IsVisible = false;
            outlet.Child = null;
            tab.OpenStateChanged?.Invoke(WorkspaceOpenState.Opening);
        }
    }
}
