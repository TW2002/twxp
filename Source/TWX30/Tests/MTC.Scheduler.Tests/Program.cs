using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MTC;
using TWXProxy.Core;

string directory = Directory.CreateTempSubdirectory("mtc-scheduler-test-").FullName;
string originalCwd = Directory.GetCurrentDirectory();
DateTimeOffset now = new(2026, 11, 27, 15, 30, 0, TimeSpan.Zero);
var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
var gameA = new MtcScheduleTarget("game-a", "localhost", 2002, "A");
var gameB = gameA with { Game = "game-b", Letter = "B" };
var daily = new MtcScheduledJob(Guid.NewGuid(), gameB, MtcScheduleKind.Mombot, "merch", "50000 o e neg skipcim",
    true, new DateOnly(2026, 11, 27), new TimeOnly(10, 30), now);
var store = new MtcScheduleStore(Path.Combine(directory, "store-test.json"));
try
{
    await store.AddAsync(daily);
    var secondStore = new MtcScheduleStore(Path.Combine(directory, "store-test.json"));
    Check((await secondStore.ReadAsync()).Single() == daily, "Schedule did not survive reopening the store");
    Check((await store.ClaimAsync(now, zone, new Dictionary<(Guid, DateTimeOffset), MtcScheduleDecision>
        { [(Guid.NewGuid(), now)] = MtcScheduleDecision.Dispatch })).Count == 0, "Another occurrence was allowed to claim the schedule");
    var ready = new Dictionary<(Guid, DateTimeOffset), MtcScheduleDecision> { [(daily.Id, now)] = MtcScheduleDecision.Dispatch };
    var claims = await Task.WhenAll(store.ClaimAsync(now, zone, ready), secondStore.ClaimAsync(now, zone, ready));
    var run = claims.SelectMany(list => list).Single();
    Check(run.CommandLine == "merch 50000 o e neg skipcim", "Mombot arguments changed");
    await store.RecordResultAsync(run, "Command dispatched");
    var saved = (await store.ReadAsync()).Single();
    Check(saved.NextRunUtc == now.AddDays(1) && saved.LastResult == "Command dispatched", "Daily schedule did not advance");
    var once = daily with { Id = Guid.NewGuid(), Daily = false };
    await store.AddAsync(once);
    Check((await store.ClaimAsync(now.AddMinutes(2), zone, new Dictionary<(Guid, DateTimeOffset), MtcScheduleDecision>
        { [(once.Id, now)] = MtcScheduleDecision.Missed })).Count == 0, "Expired one-time job ran late");
    saved = (await store.ReadAsync()).Single(job => job.Id == once.Id);
    Check(saved.NextRunUtc == null && saved.LastResult == "Missed", "Missed one-time job was not recorded");
    await secondStore.RemoveAsync(once.Id);
    Check((await store.ReadAsync()).Count == 1, "Removed schedule was not persisted");
    await store.AddAsync(once);
    var onceDecision = new Dictionary<(Guid, DateTimeOffset), MtcScheduleDecision> { [(once.Id, now)] = MtcScheduleDecision.Dispatch };
    var claimedOnce = (await store.ClaimAsync(now, zone, onceDecision)).Single();
    await store.RecordResultAsync(claimedOnce, MtcScheduleTiming.BecameBusy);
    saved = (await store.ReadAsync()).Single(job => job.Id == once.Id);
    Check(saved.WaitingForIdle && saved.NextRunUtc == now && saved.LastScheduledUtc == null,
        "Work that arrived before dispatch did not defer the original occurrence");
    await store.RemoveAsync(once.Id);

    Check(MtcScheduleTiming.Occurrence(new DateOnly(2026, 3, 8), new TimeOnly(2, 30), zone).Hour == 7,
        "DST gap did not move forward to the first valid minute");
    var repeated = MtcScheduleTiming.Occurrence(new DateOnly(2026, 11, 1), new TimeOnly(1, 30), zone);
    Check(repeated.Hour == 5 && MtcScheduleTiming.NextDaily(repeated, new TimeOnly(1, 30), zone).Day == 2,
        "DST fallback scheduled the same day twice");
    Check(MtcScheduleTiming.IsTwxScriptPath(Path.Combine(directory, "test.CTS")) &&
        !MtcScheduleTiming.IsTwxScriptPath(Path.Combine(directory, "test.py")), "Script filter accepted an invalid file");
    Console.WriteLine("PASS: schedule persistence, target matching, single claim, recurrence, missed runs, deletion and DST");

    AppPaths.SetConfiguredProgramDir(directory);
    AppBuilder.Configure<App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    Exception? failure = null;
    bool finished = false;
    Dispatcher.UIThread.Post(async () =>
    {
        try { await CheckUiAndDispatch(); }
        catch (Exception ex) { failure = ex; }
        finally { finished = true; stop.Cancel(); }
    });
    Dispatcher.UIThread.MainLoop(stop.Token);
    if (failure is not null) throw failure;
    Check(finished, "Scheduler UI test timed out");
}
finally
{
    Directory.SetCurrentDirectory(originalCwd);
    Directory.Delete(directory, recursive: true);
}

async Task CheckUiAndDispatch()
{
    var scheduler = new MtcSchedulerWindow(store, () => ([gameA, gameB], gameB), () => directory);
    scheduler.Show();
    try
    {
        scheduler.ShowRows(await store.ReadAsync());
        scheduler.UpdateLayout();
        Check(scheduler.GetLogicalDescendants().OfType<TextBlock>().Any(label => label.Text == "Scheduled scripts"),
            "Scheduler heading does not say Scheduled scripts");
        Check(scheduler.GetLogicalDescendants().OfType<TextBlock>().Any(label => label.Text == daily.Arguments), "Schedule card missing arguments");
        using var bitmap = new RenderTargetBitmap(new PixelSize(660, 520));
        bitmap.Render(scheduler);
        bitmap.Save(Path.Combine(Path.GetTempPath(), "mtc-scheduler-list.png"));

        var editor = (Window)Activator.CreateInstance(typeof(MtcSchedulerWindow).GetNestedType("ScheduleEditor", BindingFlags.NonPublic)!,
            BindingFlags.Instance | BindingFlags.NonPublic, null, [new[] { gameA, gameB }, gameB, directory], null)!;
        var dialog = editor.ShowDialog<MtcScheduledJob?>(scheduler);
        editor.GetLogicalDescendants().OfType<AutoCompleteBox>().Single().Text = "merch";
        editor.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Watermark?.ToString() == "50000 o e neg skipcim").Text = daily.Arguments;
        var date = editor.GetLogicalDescendants().OfType<CalendarDatePicker>().Single();
        Check(date.SelectedDate.HasValue && editor.GetLogicalDescendants().OfType<TimePicker>().Single().SelectedTime.HasValue,
            "Date or time picker is missing its initial value");
        editor.GetLogicalDescendants().OfType<RadioButton>().Single(button => Equals(button.Content, "Daily")).IsChecked = true;
        Check(!((Control)date.Parent!).IsVisible, "Daily mode did not hide the date picker");
        editor.UpdateLayout();
        using var editorBitmap = new RenderTargetBitmap(new PixelSize((int)editor.Bounds.Width, (int)editor.Bounds.Height));
        editorBitmap.Render(editor);
        editorBitmap.Save(Path.Combine(Path.GetTempPath(), "mtc-scheduler-editor.png"));
        editor.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, "Add schedule"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(await dialog is { Daily: true } job && job.Target == gameB && job.CommandLine == daily.CommandLine,
            "Schedule editor saved the wrong selection");
    }
    finally { scheduler.Close(); }

    var prefs = new EphemeralPreferences { ProgramDirectory = directory, ScriptsDirectory = directory, UpdateChecksEnabled = false };
    typeof(AppPreferences).GetProperty(nameof(AppPreferences.HasConfiguredSharedPaths))!.SetValue(prefs, true);
    var window = new MainWindow(prefs);
    using var interpreter = new ModInterpreter { ProgramDir = directory, ScriptDirectory = directory };
    try
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
        var clock = new SchedulerTestClock(now);
        typeof(MainWindow).GetField("_schedulerClock", Private)!.SetValue(window, clock);
        window.Show();
        var timer = (DispatcherTimer)typeof(MainWindow).GetField("_schedulerTimer", Private)!.GetValue(window)!;
        timer.Stop();
        Call("CreateStagedMtcTab");
        var tabs = ((IEnumerable)typeof(MainWindow).GetField("_mtcTabs", Private)!.GetValue(window)!).Cast<object>().ToArray();
        object? Get(object tab, string name) => tab.GetType().GetProperty(name)!.GetValue(tab);
        for (int i = 0; i < 2; i++)
        {
            var target = i == 0 ? gameA : gameB;
            var state = (GameState)Get(tabs[i], "State")!;
            state.GameName = target.Game; state.Host = target.Host; state.Port = target.Port;
            state.GameLetter = target.Letter; state.Connected = true;
        }
        Call("ActivateMtcTab", (int)Get(tabs[0], "Id")!);
        var context = (TwxRuntimeContext)Get(tabs[1], "RuntimeContext")!;
        interpreter.RuntimeContext = context;
        context.ActiveInterpreter = interpreter;
        string path = Path.Combine(directory, "scheduled-args.ts");
        File.WriteAllText(path, "setvar $observed ($ArGs & \"|\" & $aRg1 & \"|\" & $ARGC)\npause\n");
        string worker = Path.Combine(directory, "previous-command.ts");
        File.WriteAllText(worker, "pause\n");
        interpreter.Load(worker, true);
        var dispatchStore = new MtcScheduleStore(Path.Combine(directory, "mtc-schedules.json"));
        var dispatch = daily with { Id = Guid.NewGuid(), Kind = MtcScheduleKind.Script, Command = path, Arguments = "alpha beta",
            Daily = false, NextRunUtc = clock.GetUtcNow() };
        await dispatchStore.AddAsync(dispatch);
        await (Task)Call("PollMtcSchedulesAsync")!;
        Check((await dispatchStore.ReadAsync()).Single().WaitingForIdle && interpreter.Count == 1,
            "A paused TWX script did not defer the scheduled run");
        clock.Advance(TimeSpan.FromHours(2));
        await (Task)Call("PollMtcSchedulesAsync")!;
        Check((await dispatchStore.ReadAsync()).Single().WaitingForIdle && interpreter.Count == 1,
            "A long-running script lost its deferred occurrence");
        interpreter.Stop(0);
        await (Task)Call("PollMtcSchedulesAsync")!;
        clock.Advance(TimeSpan.FromSeconds(29));
        await (Task)Call("PollMtcSchedulesAsync")!;
        Check(interpreter.Count == 0, "The schedule started before the full idle window");
        Call("RecordSchedulerGameInput", tabs[0]);
        clock.Advance(TimeSpan.FromSeconds(1));
        await (Task)Call("PollMtcSchedulesAsync")!;
        for (int i = 0; i < 40; i++)
        {
            var status = (await dispatchStore.ReadAsync()).Single().LastResult;
            if (status == "Script dispatched") break;
            Check(!status.StartsWith("Failed") && !status.StartsWith("Missed"), status);
            await Task.Delay(25);
        }
        Check((await dispatchStore.ReadAsync()).Single().LastResult == "Script dispatched", "The background game did not dispatch its job");
        var script = interpreter.GetScript(0) ?? throw new Exception("Scheduled script did not pause in its target interpreter.");
        Check(script.GetVariableSnapshot().Any(variable => variable.Name.Equals("$observed", StringComparison.OrdinalIgnoreCase) &&
            variable.Value == "alpha beta|alpha|2"), "Scheduled script did not get its arguments before entry");
        Check((int)typeof(MainWindow).GetField("_activeMtcTabId", Private)!.GetValue(window)! == (int)Get(tabs[0], "Id")!,
            "Dispatching to a background game stole focus");
        Check(!script.System && !script.IsBot, "Scheduled TWX script was given special priority");
        using (var menuGame = new GameInstance(gameB.Game, gameB.Host, gameB.Port, 0, interpreter: interpreter, runtimeContext: context))
        {
            var menu = new MenuHandler(menuGame, interpreter, directory);
            foreach (char key in "$sx")
                await menu.HandleMenuCommandAsync(key);
            await menu.ExitMenuAsync();
        }
        await (Task)Call("PollMtcSchedulesAsync")!;
        Check(interpreter.Count == 0 && (await dispatchStore.ReadAsync()).Single().NextRunUtc == null,
            "$sx did not stop the ordinary scheduled script or the scheduler started it again");
        Console.WriteLine("PASS: busy TWX run defers, other-tab input does not cancel it, arguments pass, and $sx stops it without restart");

        var bot = (MTC.mombot.mombotService)Get(tabs[1], "Mombot")!;
        var botConfig = new MTC.mombot.mombotConfig { Configured = true, AcceptSelfCommands = true };
        var output = new List<string>();
        bot.AttachSession(null, null, interpreter, botConfig, bytes =>
        {
            output.Add(System.Text.Encoding.ASCII.GetString(bytes));
            return Task.CompletedTask;
        });
        botConfig.Enabled = true;
        bot.ApplyConfig(botConfig);
        string watcher = Path.Combine(directory, "watcher.ts");
        File.WriteAllText(watcher, "pause\n");
        interpreter.Load(watcher, true);
        var command = dispatch with { Id = Guid.NewGuid(), Kind = MtcScheduleKind.Mombot, Command = "listall",
            Arguments = "", NextRunUtc = clock.GetUtcNow() };
        await dispatchStore.AddAsync(command);
        await (Task)Call("PollMtcSchedulesAsync")!;
        for (int i = 0; ; i++)
        {
            var status = (await dispatchStore.ReadAsync()).Single(job => job.Id == command.Id).LastResult;
            if (status == "Command dispatched") break;
            Check(i < 40 && !status.StartsWith("Failed") && !status.StartsWith("Missed"), $"Mombot result: {status}");
            await Task.Delay(25);
        }
        Check(output.Any(line => line.Contains("watcher", StringComparison.OrdinalIgnoreCase)),
            "Scheduled Mombot command did not dispatch through the target tab's bot");
        Check((int)typeof(MainWindow).GetField("_activeMtcTabId", Private)!.GetValue(window)! == (int)Get(tabs[0], "Id")!,
            "Dispatching a background bot command stole focus");
        Console.WriteLine("PASS: just the bot and watcher do not block a scheduled Mombot command");

        var pendingCommand = new TaskCompletionSource();
        tabs[1].GetType().GetProperty("MombotLocalDispatchTail")!.SetValue(tabs[1], pendingCommand.Task);
        var canceled = command with { Id = Guid.NewGuid(), Daily = true, NextRunUtc = clock.GetUtcNow() };
        await dispatchStore.AddAsync(canceled);
        await (Task)Call("PollMtcSchedulesAsync")!;
        Check((await dispatchStore.ReadAsync()).Single(job => job.Id == canceled.Id).WaitingForIdle,
            "An in-flight bot command did not defer the schedule");
        pendingCommand.SetResult();
        await (Task)Call("PollMtcSchedulesAsync")!;
        clock.Advance(TimeSpan.FromSeconds(10));
        var terminal = (TerminalControl)typeof(MainWindow).GetMethods(Private)
            .Single(method => method.Name == "CreateTerminalControl" && method.GetParameters().Length == 1)
            .Invoke(window, [tabs[1]])!;
        terminal.SendInput = _ => { };
        typeof(TerminalControl).GetMethod("SendBytes", Private)!.Invoke(terminal, [new byte[] { (byte)'q' }]);
        interpreter.Load(worker, true);
        clock.Advance(TimeSpan.FromSeconds(21));
        await (Task)Call("PollMtcSchedulesAsync")!;
        var skipped = (await dispatchStore.ReadAsync()).Single(job => job.Id == canceled.Id);
        Check(skipped.LastResult == MtcScheduleTiming.SkippedForInput && skipped.NextRunUtc > clock.GetUtcNow() && output.Count == 1,
            "Typing in the target game did not skip only this day's occurrence");
        Console.WriteLine("PASS: typing during the quiet window skips the run even when that input starts new work");

        var stateB = (GameState)Get(tabs[1], "State")!;
        stateB.EmbeddedProxy = false;
        stateB.RemoteProxyServerId = "managed-fixture";
        var remote = command with { Id = Guid.NewGuid(), NextRunUtc = clock.GetUtcNow() };
        await dispatchStore.AddAsync(remote);
        await (Task)Call("PollMtcSchedulesAsync")!;
        Check((await dispatchStore.ReadAsync()).Single(job => job.Id == remote.Id).LastResult == MtcScheduleTiming.SkippedUnverified,
            "A remote run proceeded without verifying proxy activity");
        Console.WriteLine("PASS: managed remote proxy runs are skipped when its active scripts cannot be verified");
    }
    finally { window.Close(); }
}

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

sealed class EphemeralPreferences : AppPreferences { public override void Save() { } }

sealed class SchedulerTestClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan elapsed) => now += elapsed;
}
