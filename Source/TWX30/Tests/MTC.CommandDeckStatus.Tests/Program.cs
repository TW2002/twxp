using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MTC;
using TWXProxy.Core;

// Headless controls and temporary databases only; no application lookup or live connections.
string directory = Path.Combine(Path.GetTempPath(), "mtc-sector-status-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
AppPaths.SetConfiguredProgramDir(directory);
AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();
var prefs = new EphemeralPreferences { ProgramDirectory = directory,
    ScriptsDirectory = Path.Combine(directory, "scripts"), UpdateChecksEnabled = false };
typeof(AppPreferences).GetProperty(nameof(AppPreferences.HasConfiguredSharedPaths))!.SetValue(prefs, true);
Directory.CreateDirectory(prefs.ScriptsDirectory);
using var firstDb = new ModDatabase();
using var secondDb = new ModDatabase();
firstDb.CreateDatabase(Path.Combine(directory, "first.xdb"), new DataHeader { Sectors = 20 });
secondDb.CreateDatabase(Path.Combine(directory, "second.xdb"), new DataHeader { Sectors = 20 });
firstDb.SetSectorVar(2, "BUSTED", "1");
secondDb.SetSectorVar(2, "BUSTED", "0");
Check(MainWindow.IsSectorBusted(firstDb, 2), "Busted parameter not detected");
Check(!MainWindow.IsSectorBusted(secondDb, 2), "Cleared parameter detected as busted");
Check(!MainWindow.IsSectorBusted(firstDb, 3), "Unset parameter detected as busted");
Check(!MainWindow.IsSectorBusted(firstDb, 0), "Invalid sector detected as busted");
Check(!MainWindow.IsSectorBusted(null, 2), "Missing database detected as busted");

var window = new MainWindow(prefs) { Width = 1400, Height = 900 };
try
{
    window.Show();
    Call("CreateStagedMtcTab");
    var tabs = Field<IEnumerable>(window, "_mtcTabs").Cast<object>().ToArray();
    Check(tabs.Length == 2, "Expected two isolated test games");
    var databases = new[] { firstDb, secondDb };
    for (int i = 0; i < tabs.Length; i++)
    {
        Set(tabs[i], "Title", "Test game " + (i + 1));
        Set(tabs[i], "SessionDb", databases[i]);
        Get<TwxRuntimeContext>(tabs[i], "RuntimeContext").ActiveDatabase = databases[i];
        Get<GameState>(tabs[i], "State").Sector = 2;
    }
    object bound = Field<object>(window, "_boundMtcTab");
    typeof(MainWindow).GetField("_sessionDb", BindingFlags.Instance | BindingFlags.NonPublic)!
        .SetValue(window, Get<ModDatabase>(bound, "SessionDb"));
    Call("SetSkin", true);
    Call("SelectCommandDeckGame", Get<int>(tabs[0], "Id"));
    Refresh();
    var consoles = Field<Dictionary<int, CommandDeckConsole>>(window, "_commandDeckConsoles");
    var classicAssistantButton = Field<Button>(window, "_classicAssistantButton");
    Check(!classicAssistantButton.IsVisible, "Command Deck overflow retained the AI button");
    Check(consoles.Values.All(console => !console.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, "AI"))),
        "Command Deck console retained the AI button");
    int leftId = Get<int>(tabs[0], "Id");
    int rightId = Get<int>(tabs[1], "Id");
    var dragHandle = consoles[rightId].DragHandle;
    Point? dragStart = dragHandle.TranslatePoint(new Point(25, dragHandle.Bounds.Height / 2), window);
    Point? dropPoint = consoles[leftId].TranslatePoint(new Point(40, 40), window);
    Check(dragStart.HasValue && dropPoint.HasValue, "Console drag coordinates were unavailable");
    window.MouseDown(dragStart.GetValueOrDefault(), MouseButton.Left, RawInputModifiers.LeftMouseButton);
    window.MouseMove(dropPoint.GetValueOrDefault(), RawInputModifiers.LeftMouseButton);
    Check(Field<Border>(window, "_commandDeckDragGhost").IsVisible,
        "Dragging a console did not show its drag preview");
    Check(consoles[leftId].BorderThickness.Left == 4,
        "The intended destination console was not highlighted");
    window.MouseUp(dropPoint.GetValueOrDefault(), MouseButton.Left, RawInputModifiers.None);
    Refresh();
    Check(!Field<Border>(window, "_commandDeckDragGhost").IsVisible,
        "The drag preview remained after dropping the console");
    Check(Grid.GetColumn(consoles[rightId]) == 0 && Grid.GetColumn(consoles[leftId]) == 1,
        "Dragging the upper-right console left did not shift the upper-left console right");
    Check(Field<IEnumerable>(window, "_mtcTabs").Cast<object>().First() == tabs[0],
        "Deck reordering unexpectedly changed classic tab order");
    Call("SetSkin", false);
    Check(classicAssistantButton.IsEffectivelyVisible, "Classic toolbar did not restore the AI button");
    Call("SetSkin", true);
    Check(!classicAssistantButton.IsVisible, "Returning to Command Deck showed the AI button");
    Refresh();
    consoles = Field<Dictionary<int, CommandDeckConsole>>(window, "_commandDeckConsoles");
    Check(Grid.GetColumn(consoles[rightId]) == 0 && Grid.GetColumn(consoles[leftId]) == 1,
        "Deck order was lost when the layout was rebuilt");
    Call("ReorderCommandDeckConsole", rightId, 1);
    Call("SelectCommandDeckGame", leftId);
    Refresh();
    Check(Grid.GetColumn(consoles[leftId]) == 0 && Grid.GetColumn(consoles[rightId]) == 1,
        "Restoring the deck order did not restore tile positions");
    Border Badge(int index) => Field<Border>(consoles[Get<int>(tabs[index], "Id")], "_bustIndicator");
    Check(Badge(0).IsEffectivelyVisible, "First console did not show its BUST indicator");
    Check(!Badge(1).IsVisible, "Second console inherited first game's bust");
    Check(Field<Border>(window, "_deckSectorBustIndicator").IsEffectivelyVisible, "Selected-sector indicator missing");
    Check(((TextBlock)Badge(0).Child!).Text == "BUST", "Wrong indicator label");
    Check(((ISolidColorBrush)((TextBlock)Badge(0).Child!).Foreground!).Color == Colors.White, "Indicator text not white");
    Check(((ISolidColorBrush)Badge(0).Background!).Color == Color.FromRgb(196, 48, 48), "Indicator background not classic red");
    Check(Badge(0).Bounds.Width > 20 && Badge(0).Bounds.Height > 10, "Indicator not laid out");
    Color FrameColor(int index) => ((ISolidColorBrush)consoles[Get<int>(tabs[index], "Id")].BorderBrush!).Color;
    Color WorkspaceColor() => ((ISolidColorBrush)window.Background!).Color;
    Color DeckColor() => ((ISolidColorBrush)typeof(MainWindow).GetField("HudWindow",
        BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!).Color;
    Color alertColor = Color.Parse("#e83845");
    Color normalWorkspace = WorkspaceColor();
    Color normalDeck = DeckColor();
    Call("TriggerRedAlert");
    Refresh();
    Check(FrameColor(0) == alertColor && FrameColor(1) != alertColor,
        $"Red alert did not stay on its console frame: first={FrameColor(0)}, second={FrameColor(1)}, firstState={Get<bool>(tabs[0], "RedAlertEnabled")}, secondState={Get<bool>(tabs[1], "RedAlertEnabled")}");
    Check(WorkspaceColor() == normalWorkspace && DeckColor() == normalDeck,
        "Red alert tinted the command deck workspace");
    Save("deck-red-alert");
    Call("SelectCommandDeckGame", Get<int>(tabs[1], "Id"));
    Refresh();
    Check(FrameColor(0) == alertColor && FrameColor(1) != alertColor,
        "Switching games moved the red alert to the selected console");
    Call("TriggerRedAlert");
    Refresh();
    Check(FrameColor(0) == alertColor && FrameColor(1) == alertColor,
        "Second game's red alert affected the first game");
    Call("ClearRedAlert");
    Refresh();
    Check(FrameColor(0) == alertColor && FrameColor(1) != alertColor,
        "Clearing one red alert changed another game's frame");
    Call("SelectCommandDeckGame", Get<int>(tabs[0], "Id"));
    Call("SetSkin", false);
    Refresh();
    Check(DeckColor() == Color.FromRgb(19, 7, 10), "Classic red alert palette did not return");
    Call("SetSkin", true);
    Refresh();
    consoles = Field<Dictionary<int, CommandDeckConsole>>(window, "_commandDeckConsoles");
    Check(FrameColor(0) == alertColor && WorkspaceColor() != Color.FromRgb(54, 20, 24) && DeckColor() == normalDeck,
        "Returning to command deck did not isolate the alert frame");
    Call("ClearRedAlert");
    Refresh();
    Save("deck-bust-desktop");
    window.Width = 980; window.Height = 760;
    Refresh();
    var console = consoles[Get<int>(tabs[0], "Id")];
    var badgeOrigin = Badge(0).TranslatePoint(default, console);
    Check(badgeOrigin is { } origin && origin.X >= 0 && origin.Y >= 0 &&
        origin.X + Badge(0).Bounds.Width <= console.Bounds.Width &&
        origin.Y + Badge(0).Bounds.Height <= console.Bounds.Height,
        "Compact console clipped its BUST indicator");
    Save("deck-bust-compact");

    var gameTerminal = console.GetVisualDescendants().OfType<TerminalControl>().Single();
    var gameBuffer = Get<TerminalBuffer>(tabs[0], "Buffer");
    gameBuffer.ClearAll();
    int rowsWithoutComms = gameBuffer.Rows;
    var gameParser = Get<AnsiParser>(tabs[0], "Parser");
    gameParser.Feed(string.Join("\r\n", Enumerable.Range(1, rowsWithoutComms).Select(n => $"line {n:D3}")));
    double TerminalScale() => gameTerminal.TransformToVisual(console)!.Value.M22;
    double originalScale = TerminalScale();
    console.SetCommVisible(true);
    Refresh();
    Check(Math.Abs(TerminalScale() - originalScale) < 0.001, "COMMS changed the game's effective font scale");
    Check(gameBuffer.Rows < rowsWithoutComms, "COMMS did not reduce the game's visible rows");
    Check(gameBuffer.ScrollbackCount > 0 && new string(gameBuffer.GetScrollbackLine(0).Take(8).Select(cell => cell.Char).ToArray()) == "line 001",
        "Opening COMMS lost lines instead of moving them to scrollback");
    Save("deck-comms-fixed-font");
    console.SetCommVisible(false);
    Refresh();
    Check(Math.Abs(TerminalScale() - originalScale) < 0.001 && gameBuffer.Rows == rowsWithoutComms,
        "Closing COMMS did not restore the original terminal height at the same font scale");
    Console.WriteLine("PASS: COMMS reduces visible game rows without shrinking the font or losing scrollback.");

    Call("SelectCommandDeckGame", Get<int>(tabs[1], "Id"));
    Refresh();
    Check(!Field<Border>(window, "_deckSectorBustIndicator").IsVisible, "Selected-sector bust did not clear on game switch");
    Check(Badge(0).IsVisible && !Badge(1).IsVisible, "Game switch changed another console's bust");
    secondDb.SetSectorVar(2, "BUSTED", "1");
    Refresh();
    Check(Badge(1).IsVisible && Field<Border>(window, "_deckSectorBustIndicator").IsVisible, "New bust not refreshed");
    Get<GameState>(tabs[1], "State").Sector = 3;
    Refresh();
    Check(!Badge(1).IsVisible && !Field<Border>(window, "_deckSectorBustIndicator").IsVisible, "Sector change kept old bust");
    firstDb.SetSectorVar(2, "BUSTED", "0");
    Refresh();
    Check(!Badge(0).IsVisible, "Background game's cleared bust stayed visible");

    Get<GameState>(tabs[1], "State").Sector = 2;
    Call("SetSkin", false);
    Refresh();
    Check(Field<Border>(window, "_sectorBustIndicator").IsEffectivelyVisible, "Classic BUST indicator regressed");
    Call("SetSkin", true);
    Refresh();
    Check(Field<Border>(window, "_deckSectorBustIndicator").IsEffectivelyVisible, "Deck rebuild lost selected bust");
    consoles = Field<Dictionary<int, CommandDeckConsole>>(window, "_commandDeckConsoles");
    Check(Badge(1).IsEffectivelyVisible && !Badge(0).IsVisible, "Deck rebuild lost per-game ownership");
    secondDb.CloseDatabase();
    Refresh();
    Check(!Badge(1).IsVisible && !Field<Border>(window, "_deckSectorBustIndicator").IsVisible, "Closed database kept stale bust");
    Call("SelectCommandDeckGame", leftId);
    var commandGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Set(tabs[0], "MombotLocalDispatchTail", commandGate.Task);
    var dispatchStart = Stopwatch.StartNew();
    var queuedCommand = (Task)Call("DispatchMombotLocalInputAsync", "__dispatch_probe__")!;
    Check(dispatchStart.Elapsed < TimeSpan.FromSeconds(1) && !queuedCommand.IsCompleted,
        "A queued native Mombot command blocked the Command Deck UI");
    Call("SelectCommandDeckGame", rightId);
    Check(Get<int>(Field<object>(window, "_boundMtcTab"), "Id") == rightId,
        "A pending native Mombot command prevented selecting another game");
    commandGate.SetResult();
    var commandDeadline = Stopwatch.StartNew();
    while (!queuedCommand.IsCompleted && commandDeadline.Elapsed < TimeSpan.FromSeconds(5))
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
    Check(queuedCommand.IsCompletedSuccessfully, "The queued native Mombot command did not finish");
    Console.WriteLine("PASS: bust ownership, active/background updates, sector changes, clearing, closed database, classic/deck round trip, white-on-red rendering.");
    Console.WriteLine("Headless screenshots: " + directory);
}
finally { window.Close(); }

void Refresh()
{
    object owner = typeof(MainWindow).GetProperty("ActiveMtcTab", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    using var scope = GlobalModules.UseRuntimeContext(Get<TwxRuntimeContext>(owner, "RuntimeContext"));
    Call("RefreshInfoPanels");
    Call("RefreshCommandDeckMetadata");
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
}
void Save(string name)
{
    using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
    bitmap.Render(window);
    bitmap.Save(Path.Combine(directory, name + ".png"));
}
object? Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
static T Get<T>(object owner, string name) => (T)owner.GetType().GetProperty(name)!.GetValue(owner)!;
static void Set(object owner, string name, object value) => owner.GetType().GetProperty(name)!.SetValue(owner, value);
static void Check(bool value, string message) { if (!value) throw new Exception(message); }
sealed class EphemeralPreferences : AppPreferences { public override void Save() { } }
