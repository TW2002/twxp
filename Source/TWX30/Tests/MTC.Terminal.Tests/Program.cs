using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using MTC;

AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var buffer = new TerminalBuffer(80, 24) { ScrollbackLines = 100 };
for (int i = 0; i < 100; i++)
    buffer.ScrollUp();

int sent = 0;
var terminal = new TerminalControl(buffer) { IsConnected = true, SendInput = _ => sent++ };
var offsetField = typeof(TerminalControl).GetField("_scrollOffset", BindingFlags.Instance | BindingFlags.NonPublic)!;
int Offset() => (int)offsetField.GetValue(terminal)!;
void Press(Key key)
{
    var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
    terminal.RaiseEvent(args);
    if (!args.Handled)
        throw new Exception($"{key} was not handled by the terminal.");
}
void Check(int expected)
{
    if (Offset() != expected || sent != 0)
        throw new Exception($"Expected offset {expected} with no server input; got {Offset()} and {sent} sends.");
}

Press(Key.PageUp);
Check(23);
Press(Key.PageUp);
Check(46);
Press(Key.PageDown);
Check(23);
Press(Key.PageDown);
Check(0);
Press(Key.PageDown);
Check(0);

offsetField.SetValue(terminal, 95);
Press(Key.PageUp);
Check(100);
terminal.IsConnected = false;
Press(Key.PageDown);
Check(77);
Press(Key.End);
Check(0);
Press(Key.PageUp);
Check(23);
terminal.IsConnected = true;
Press(Key.End);
Check(0);
Press(Key.End);
Check(0);

Console.WriteLine("PASS Page Up, Page Down, and End navigate local scrollback without sending game input");
