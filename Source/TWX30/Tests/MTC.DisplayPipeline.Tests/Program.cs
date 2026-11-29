using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using MTC;
using TWXProxy.Core;

string directory = Path.Combine(Path.GetTempPath(), "mtc-display-pipeline-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
AppPaths.SetConfiguredProgramDir(directory);
AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var prefs = new EphemeralPreferences { ProgramDirectory = directory,
    ScriptsDirectory = Path.Combine(directory, "scripts"), UpdateChecksEnabled = false };
typeof(AppPreferences).GetProperty(nameof(AppPreferences.HasConfiguredSharedPaths))!.SetValue(prefs, true);
Directory.CreateDirectory(prefs.ScriptsDirectory);
var window = new MainWindow(prefs) { Width = 1600, Height = 1000 };
try
{
    window.Show();
    for (int i = 0; i < 4; i++)
        Call("CreateStagedMtcTab");
    var tabs = Field<IEnumerable>(window, "_mtcTabs").Cast<object>().ToArray();
    Check(tabs.Length == 5, "Expected two Command Deck pages");
    Call("SetSkin", true);
    int firstId = Get<int>(tabs[0], "Id");
    int hiddenId = Get<int>(tabs[4], "Id");
    Call("SelectCommandDeckGame", firstId);
    Check(Field<int>(tabs[4], "DeckConsoleVisible") == 0, "Target game was not on a hidden deck");

    var actual = Get<TerminalBuffer>(tabs[4], "Buffer");
    var parser = Get<AnsiParser>(tabs[4], "Parser");
    actual.ClearAll();
    actual.ScrollbackLines = 20_000;
    parser.ResetState();
    var expected = new TerminalBuffer(actual.Columns, actual.Rows) { ScrollbackLines = 20_000 };
    var expectedParser = new AnsiParser(expected);

    var output = new StringBuilder();
    for (int i = 0; i < 18_000; i++)
        output.Append("\x1b[3").Append(i % 7 + 1).Append("mROW ").Append(i.ToString("D5"))
            .Append(" : continuing ANSI output while another deck is selected\x1b[0m\r\n");
    byte[] bytes = Encoding.Latin1.GetBytes(output.ToString());
    Check(bytes.Length > 512 * 1024, "Test output must exceed the old snapshot limit");
    expectedParser.Feed(bytes, bytes.Length);

    MethodInfo enqueue = typeof(MainWindow).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
        .Single(method => method.Name == "EnqueueDisplayChunk" && method.GetParameters().Length == 3);
    for (int offset = 0; offset < bytes.Length; offset += 1_023)
    {
        byte[] chunk = bytes.AsSpan(offset, Math.Min(1_023, bytes.Length - offset)).ToArray();
        enqueue.Invoke(window, [tabs[4], chunk, false]);
    }

    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    using var monitor = DispatcherTimer.Run(() =>
    {
        if (Field<int>(tabs[4], "PendingDisplayChunkCount") != 0)
            return true;
        stop.Cancel();
        return false;
    }, TimeSpan.FromMilliseconds(20));
    Dispatcher.UIThread.MainLoop(stop.Token);
    Check(Field<int>(tabs[4], "PendingDisplayChunkCount") == 0,
        $"Hidden game output failed to drain: chunks={Field<int>(tabs[4], "PendingDisplayChunkCount")}, " +
        $"bytes={Field<long>(tabs[4], "PendingDisplayByteCount")}, " +
        $"scheduled={Field<int>(tabs[4], "DisplayDrainScheduled")}, lines={actual.ScrollbackCount}");
    Compare(actual, expected);

    Call("SelectCommandDeckGame", hiddenId);
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
    Check(Field<int>(tabs[4], "DeckConsoleVisible") == 1, "Target game did not become visible");
    expected.Resize(actual.Columns, actual.Rows);
    Compare(actual, expected);

    actual.ClearAll();
    parser.ResetState();
    expected = new TerminalBuffer(actual.Columns, actual.Rows) { ScrollbackLines = 20_000 };
    expectedParser = new AnsiParser(expected);
    output.Clear();
    for (int i = 0; i < 4_000; i++)
        output.Append("\x1b[1;36mSWITCH ").Append(i.ToString("D5"))
            .Append(" while incoming data continues\x1b[0m\r\n");
    byte[] switchingBytes = Encoding.Latin1.GetBytes(output.ToString());
    expectedParser.Feed(switchingBytes, switchingBytes.Length);
    var sender = Task.Run(async () =>
    {
        for (int offset = 0; offset < switchingBytes.Length; offset += 257)
        {
            byte[] chunk = switchingBytes.AsSpan(offset, Math.Min(257, switchingBytes.Length - offset)).ToArray();
            enqueue.Invoke(window, [tabs[4], chunk, false]);
            if (offset % (257 * 8) == 0)
                await Task.Delay(1);
        }
    });
    int switches = 0;
    using var switchStop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    using var switchTimer = DispatcherTimer.Run(() =>
    {
        Call("SelectCommandDeckGame", ++switches % 2 == 0 ? hiddenId : firstId);
        if (!sender.IsCompleted || Field<int>(tabs[4], "PendingDisplayChunkCount") != 0)
            return true;
        switchStop.Cancel();
        return false;
    }, TimeSpan.FromMilliseconds(15));
    Dispatcher.UIThread.MainLoop(switchStop.Token);
    sender.GetAwaiter().GetResult();
    Check(switches > 2, "Decks did not switch during incoming output");
    Check(Field<int>(tabs[4], "PendingDisplayChunkCount") == 0, "Switching output failed to drain");
    expected.Resize(actual.Columns, actual.Rows);
    Compare(actual, expected);
    Console.WriteLine($"PASS hidden Command Deck retained {bytes.Length:N0} ordered ANSI bytes and {switches} live deck switches");

    Call("SelectCommandDeckGame", firstId);
    actual.ClearAll();
    parser.ResetState();
    prefs.ConserveMemory = true;
    Call("ApplyConserveMemoryPreference");
    var cappedOutput = new StringBuilder();
    for (int i = 0; i < 600; i++)
        cappedOutput.Append(i.ToString("D5")).Append(' ').Append('x', 1016).Append("\r\n");
    byte[] cappedBytes = Encoding.Latin1.GetBytes(cappedOutput.ToString());
    Check(cappedBytes.Length == 600 * 1024, "Expected fixed-width test rows");
    for (int offset = 0; offset < cappedBytes.Length; offset += 1003)
        enqueue.Invoke(window, [tabs[4], cappedBytes.AsSpan(offset, Math.Min(1003, cappedBytes.Length - offset)).ToArray(), false]);
    Check(Field<int>(tabs[4], "InactiveDisplaySnapshotLength") == 512 * 1024, "Inactive output exceeded 512 KB");
    Check(Field<int>(tabs[4], "PendingDisplayChunkCount") == 0, "Inactive output entered the display queue");
    Check(actual.ScrollbackCount == 0, "Inactive output was parsed in conservation mode");

    expected = new TerminalBuffer(actual.Columns, actual.Rows) { ScrollbackLines = 20_000 };
    expectedParser = new AnsiParser(expected);
    byte[] tail = cappedBytes.AsSpan(cappedBytes.Length - 512 * 1024).ToArray();
    expectedParser.Feed(tail, tail.Length);
    Call("SelectCommandDeckGame", hiddenId);
    using var cappedStop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    using var cappedTimer = DispatcherTimer.Run(() =>
    {
        if (Field<int>(tabs[4], "PendingDisplayChunkCount") != 0)
            return true;
        cappedStop.Cancel();
        return false;
    }, TimeSpan.FromMilliseconds(20));
    Dispatcher.UIThread.MainLoop(cappedStop.Token);
    expected.Resize(actual.Columns, actual.Rows);
    Compare(actual, expected);

    Call("SelectCommandDeckGame", firstId);
    byte[] pending = Encoding.Latin1.GetBytes("MISSING WHILE HIDDEN\r\n");
    enqueue.Invoke(window, [tabs[4], pending, false]);
    prefs.ConserveMemory = false;
    Call("ApplyConserveMemoryPreference");
    Check(Field<int>(tabs[4], "InactiveDisplaySnapshotLength") == 0, "Disabling conservation left a snapshot");
    Check(Get<byte[]>(tabs[4], "InactiveDisplaySnapshotBuffer").Length == 0, "Disabling conservation retained the ring");
    using var disabledStop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    using var disabledTimer = DispatcherTimer.Run(() =>
    {
        if (Field<int>(tabs[4], "PendingDisplayChunkCount") != 0)
            return true;
        disabledStop.Cancel();
        return false;
    }, TimeSpan.FromMilliseconds(20));
    Dispatcher.UIThread.MainLoop(disabledStop.Token);
    expectedParser.Feed(pending, pending.Length);
    Compare(actual, expected);
    Console.WriteLine("PASS opt-in 512 KB inactive buffer and live preference toggle");

    actual.ClearAll();
    parser.ResetState();
    expected = new TerminalBuffer(actual.Columns, actual.Rows) { ScrollbackLines = 20_000 };
    expectedParser = new AnsiParser(expected);
    byte[] beforeToggle = Encoding.Latin1.GetBytes("BEFORE THE TOGGLE\r\n");
    byte[] afterToggle = Encoding.Latin1.GetBytes("AFTER THE TOGGLE\r\n");
    enqueue.Invoke(window, [tabs[4], beforeToggle, false]);
    prefs.ConserveMemory = true;
    Call("ApplyConserveMemoryPreference");
    enqueue.Invoke(window, [tabs[4], afterToggle, false]);
    Check(Field<int>(tabs[4], "InactiveDisplaySnapshotLength") == afterToggle.Length,
        "New output did not enter the 512 KB ring");
    prefs.ConserveMemory = false;
    Call("ApplyConserveMemoryPreference");
    using var orderedStop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    using var orderedTimer = DispatcherTimer.Run(() =>
    {
        if (Field<int>(tabs[4], "PendingDisplayChunkCount") != 0)
            return true;
        orderedStop.Cancel();
        return false;
    }, TimeSpan.FromMilliseconds(20));
    Dispatcher.UIThread.MainLoop(orderedStop.Token);
    expectedParser.Feed(beforeToggle, beforeToggle.Length);
    expectedParser.Feed(afterToggle, afterToggle.Length);
    Compare(actual, expected);
    Console.WriteLine("PASS mode toggles preserve old-then-new output order");

    using var pauseStop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    Exception? pauseFailure = null;
    bool pauseFinished = false;
    Dispatcher.UIThread.Post(async () =>
    {
        try
        {
            await VerifyDisplayPause(tabs[0], embedded: false, pauseStop.Token);
            await VerifyDisplayPause(tabs[4], embedded: true, pauseStop.Token);
            pauseFinished = true;
        }
        catch (Exception ex) { pauseFailure = ex; }
        finally { pauseStop.Cancel(); }
    });
    Dispatcher.UIThread.MainLoop(pauseStop.Token);
    if (pauseFailure != null) throw pauseFailure;
    Check(pauseFinished, "Display pause integration did not finish");
}
finally
{
    window.Close();
}

async Task VerifyDisplayPause(object tab, bool embedded, CancellationToken cancellation)
{
    string name = embedded ? "pause-embedded" : "pause-direct";
    Call("SelectCommandDeckGame", Get<int>(tab, "Id"));
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    var state = Get<GameState>(tab, "State");
    state.GameName = name;
    state.Host = "127.0.0.1";
    state.Port = port;
    state.EmbeddedProxy = embedded;
    state.ListenForConnections = false;
    var runtime = Get<TwxRuntimeContext>(tab, "RuntimeContext");
    var telnet = Get<TelnetClient>(tab, "Telnet");
    var log = Get<ModLog>(tab, "SessionLog");
    var buffer = Get<TerminalBuffer>(tab, "Buffer");
    var parser = Get<AnsiParser>(tab, "Parser");
    Action<byte[], int, int>? oldObserver = parser.RawBytesObserved;
    var recorded = new System.Collections.Concurrent.ConcurrentQueue<string>();
    parser.RawBytesObserved = (bytes, offset, count) =>
        recorded.Enqueue(Encoding.Latin1.GetString(bytes, offset, count));
    using var directInterpreter = embedded ? null : new ModInterpreter
    {
        ProgramDir = directory, ScriptDirectory = directory, RuntimeContext = runtime,
    };
    var accepted = listener.AcceptTcpClientAsync(cancellation).AsTask();
    GameInstance? game = null;
    try
    {
        if (embedded)
        {
            await (Task)Call("DoConnectEmbeddedAsync")!;
            game = Field<GameInstance>(window, "_gameInstance");
            await game.ConnectToServerAsync().WaitAsync(cancellation);
        }
        else
        {
            runtime.ActiveInterpreter = directInterpreter;
            await telnet.ConnectAsync(state.Host, port).WaitAsync(cancellation);
        }

        using var peer = await accepted;
        log.LogDirectory = directory;
        log.SetLogIdentity(name);
        log.LogEnabled = true;
        log.LogData = true;
        string script = Path.Combine(directory, name + ".ts");
        File.WriteAllText(script, """
            settextlinetrigger pausedline :seen "PAUSED SERVER OUTPUT"
            pause
            :seen
            setvar $pause_test_seen 1
            savevar $pause_test_seen
            halt
            """);
        using (GlobalModules.UseRuntimeContext(runtime))
            runtime.ActiveInterpreter!.LoadAtLabel(script, true, string.Empty);

        await peer.GetStream().WriteAsync("LIVE BEFORE PAUSE\r\n"u8.ToArray(), cancellation);
        await Until(() => ScreenHas(buffer, "LIVE BEFORE PAUSE"), "initial output was not drawn");
        Call("SetTerminalLivePaused", true);
        Check(game is null || game.GetClientType(0) == ClientType.Standard, "Display pause made the embedded client deaf");
        await peer.GetStream().WriteAsync("PAUSED SERVER OUTPUT\r\n"u8.ToArray(), cancellation);
        await Until(() => log.LogFilename.Length > 0 && File.ReadAllText(log.LogFilename).Contains("PAUSED SERVER OUTPUT") &&
            runtime.CurrentGameVars.ContainsKey("$PAUSE_TEST_SEEN"), "paused output did not reach the log and script");
        Check(Field<int>(tab, "PendingDisplayChunkCount") == 0 && Field<int>(tab, "InactiveDisplaySnapshotLength") == 0,
            "Paused output accumulated in the display pipeline");
        Check(!ScreenHas(buffer, "PAUSED SERVER OUTPUT") && string.Concat(recorded).Contains("PAUSED SERVER OUTPUT"),
            "Paused output was drawn or omitted from terminal recording");

        if (game != null) game.SetClientType(0, ClientType.Deaf);
        Call("SetTerminalLivePaused", false);
        Check(game is null || game.GetClientType(0) == ClientType.Deaf, "Resuming display cleared explicit client deafness");
        if (game != null) game.SetClientType(0, ClientType.Standard);
        await peer.GetStream().WriteAsync("LIVE AFTER RESUME\r\n"u8.ToArray(), cancellation);
        await Until(() => ScreenHas(buffer, "LIVE AFTER RESUME"), "new output was not drawn after resume");
        Check(!ScreenHas(buffer, "PAUSED SERVER OUTPUT"), "Resume replayed paused output");
        Console.WriteLine($"PASS {name}: display pause leaves disk logging, recording and script triggers live");
    }
    finally
    {
        parser.RawBytesObserved = oldObserver;
        if (game != null)
            await (Task)Call("StopEmbeddedAsync")!;
        else
        {
            telnet.Disconnect();
            runtime.ActiveInterpreter = null;
        }
    }

    async Task Until(Func<bool> predicate, string error)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (predicate()) return;
            await Task.Delay(20, cancellation);
        }
        throw new Exception($"{name}: {error}");
    }
}

static bool ScreenHas(TerminalBuffer buffer, string text)
{
    for (int row = 0; row < buffer.Rows; row++)
    {
        var line = new StringBuilder(buffer.Columns);
        for (int col = 0; col < buffer.Columns; col++)
            line.Append(buffer[row, col].Char);
        if (line.ToString().Contains(text, StringComparison.Ordinal)) return true;
    }
    return false;
}

void Compare(TerminalBuffer actual, TerminalBuffer expected)
{
    Check(actual.ScrollbackCount == expected.ScrollbackCount,
        $"Scrollback differs: {actual.ScrollbackCount} vs {expected.ScrollbackCount}");
    Check(actual.Rows == expected.Rows && actual.Columns == expected.Columns,
        $"Terminal dimensions differ: {actual.Columns}x{actual.Rows} vs {expected.Columns}x{expected.Rows}");
    for (int row = 0; row < actual.Rows; row++)
        for (int col = 0; col < actual.Columns; col++)
            Check(actual[row, col].Equals(expected[row, col]), $"Cell differs at {row},{col}");
    for (int row = 0; row < actual.ScrollbackCount; row++)
    {
        var left = actual.GetScrollbackLine(row);
        var right = expected.GetScrollbackLine(row);
        Check(left.Length == right.Length, $"Scrollback width differs at {row}");
        for (int col = 0; col < left.Length; col++)
            Check(left[col].Equals(right[col]), $"Scrollback cell differs at {row},{col}");
    }
}

object? Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(owner)!;
static T Get<T>(object owner, string name) => (T)owner.GetType().GetProperty(name)!.GetValue(owner)!;
static void Check(bool value, string message) { if (!value) throw new Exception(message); }
sealed class EphemeralPreferences : AppPreferences { public override void Save() { } }
