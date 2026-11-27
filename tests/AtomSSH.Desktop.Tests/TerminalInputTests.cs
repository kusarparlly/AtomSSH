using System.Threading.Channels;
using AtomSSH.Core.Ports;
using AtomSSH.Core.Results;
using AtomSSH.Core.Terminal;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Desktop.Terminal;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using VirtualTerminal;

namespace AtomSSH.Desktop.Tests;

public sealed class TerminalInputTests
{
    [Fact]
    public async Task EnterSendsOneCarriageReturnPerPressAndHonorsRemoteNewlineMode()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await ui.Dispatch(async () =>
        {
            var channel = new RecordingChannel();
            var terminal = new RemoteTerminal(channel, timeout.Token);
            using var screen = new TerminalControl { CurrentSession = terminal, AllowDirectInput = true };
            var window = new Window { Content = screen };
            try
            {
                window.Show();
                screen.Focus();
                void Enter()
                {
                    window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                    window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                }
                async Task Expect(string input) => Assert.Equal(System.Text.Encoding.UTF8.GetBytes(input),
                    await channel.Sent.Reader.ReadAsync(timeout.Token));

                Enter();
                await Expect("\r");
                Enter();
                Enter();
                await Expect("\r");
                await Expect("\r");

                terminal.Decoder.Write("\u001b[20h"u8);
                Enter();
                await Expect("\r\n");
                terminal.Decoder.Write("\u001b[20l"u8);
                Enter();
                await Expect("\r");

                await window.Clipboard!.SetTextAsync("first\r\nsecond\nthird");
                TerminalControl.PasteCommand.Execute(screen);
                await Expect("first\rsecond\rthird");
            }
            finally
            {
                window.Close();
                await terminal.DrainAsync();
            }
        }, timeout.Token);
    }

    private sealed class TestApp : Avalonia.Application
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }

    private sealed class RecordingChannel : ITerminalChannel
    {
        public Channel<byte[]> Sent { get; } = Channel.CreateUnbounded<byte[]>();
        public TerminalChannelId Id { get; } = TerminalChannelId.New();
        public SshSessionInstanceId SessionId { get; } = SshSessionInstanceId.New();
        public TerminalChannelSettings Settings { get; } = TerminalChannelSettings.Resolve(null, null);

        public async Task<OperationResult<int>> ReadAsync(Memory<byte> output, CancellationToken token)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return OperationResult<int>.Success(0);
        }

        public Task<OperationResult> SendAsync(ReadOnlyMemory<byte> input, CancellationToken token)
        {
            Sent.Writer.TryWrite(input.ToArray());
            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> ResizeAsync(TerminalSize size, CancellationToken token) =>
            Task.FromResult(OperationResult.Success());
    }
}
