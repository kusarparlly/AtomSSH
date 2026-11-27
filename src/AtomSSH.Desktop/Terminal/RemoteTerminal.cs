using System.Threading.Channels;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using Avalonia.Threading;
using VirtualTerminal.Session;

namespace AtomSSH.Desktop.Terminal;

internal sealed class RemoteTerminal : TerminalSession
{
    private readonly ITerminalChannel _channel;
    private readonly System.Text.Encoding _encoding;
    private readonly System.Text.Decoder _incoming;
    private readonly System.Text.Decoder _uiInput = System.Text.Encoding.UTF8.GetDecoder();
    private static byte[] ConvertChunk(ReadOnlySpan<byte> data, System.Text.Decoder decoder, System.Text.Encoding target, int maxChars)
    {
        var chars = new char[maxChars];
        var count = decoder.GetChars(data, chars, false);
        return target.GetBytes(chars, 0, count);
    }
    private readonly CancellationTokenSource _lifetime;
    private readonly Channel<Output> _outgoing = Channel.CreateBounded<Output>(128);
    private readonly Task _pumps;
    public event Action<SshError?>? Ended;

    public RemoteTerminal(ITerminalChannel channel, CancellationToken windowToken)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        _encoding = System.Text.Encoding.GetEncoding(channel.Settings.Encoding.Value);
        _incoming = _encoding.GetDecoder();
        Buffer.SetScrollbackMax(channel.Settings.ScrollbackLines.Value);
        // An xterm SSH session starts with Enter sending CR. The peer can enable LNM with CSI 20 h.
        InternalDecoder.State.Modes.LineFeedNewLine = false;
        _channel = channel;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(windowToken);
        _pumps = Task.WhenAll(Task.Run(ReadRemoteAsync), Task.Run(WriteRemoteAsync));
    }

    public override void Write(ReadOnlySpan<byte> data)
    {
        if (!data.IsEmpty)
            Enqueue(new Output(_encoding.CodePage == 65001 ? data.ToArray() : ConvertChunk(data, _uiInput, _encoding, System.Text.Encoding.UTF8.GetMaxCharCount(data.Length)), null));
    }

    public override void Resize(ushort columns, ushort rows, bool pushScrollback = true)
    {
        if (columns == 0 || rows == 0)
            return;
        base.Resize(columns, rows, pushScrollback);
        Enqueue(new Output(null, new TerminalSize(columns, rows)));
    }

    private void Enqueue(Output message)
    {
        if (!_lifetime.IsCancellationRequested && !_outgoing.Writer.TryWrite(message))
            Finish(new SshError(SshErrorKind.Network, "Terminal input could not keep up with the connection."));
    }

    private async Task ReadRemoteAsync()
    {
        var buffer = new byte[16 * 1024];
        var token = _lifetime.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var read = await _channel.ReadAsync(buffer, token).ConfigureAwait(false);
                if (!read.Succeeded || read.Value == 0)
                {
                    Finish(read.Error);
                    return;
                }
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                        return;
                    if (_encoding.CodePage == 65001) Decoder.Write(buffer.AsSpan(0, read.Value));
                    else Decoder.Write(ConvertChunk(buffer.AsSpan(0, read.Value), _incoming, System.Text.Encoding.UTF8, _encoding.GetMaxCharCount(read.Value)));
                    NotifyBufferUpdated();
                });
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Finish(new SshError(SshErrorKind.Protocol, "Terminal output stopped.")); }
    }

    private async Task WriteRemoteAsync()
    {
        var token = _lifetime.Token;
        try
        {
            await foreach (var message in _outgoing.Reader.ReadAllAsync(token))
            {
                var sent = message.Size is { } size
                    ? await _channel.ResizeAsync(size, token).ConfigureAwait(false)
                    : await _channel.SendAsync(message.Bytes!, token).ConfigureAwait(false);
                if (!sent.Succeeded)
                {
                    Finish(sent.Error);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Finish(new SshError(SshErrorKind.Protocol, "Terminal input stopped.")); }
    }

    private int _finished;

    private void Finish(SshError? error)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0)
            return;
        _lifetime.Cancel();
        _outgoing.Writer.TryComplete();
        Dispatcher.UIThread.Post(() => Ended?.Invoke(error));
    }

    protected override void Dispose(bool disposing)
    {
        if (!disposing)
            return;
        Finish(null);
    }

    internal async Task DrainAsync()
    {
        Dispose();
        await _pumps.ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private sealed record Output(byte[]? Bytes, TerminalSize? Size);
}
