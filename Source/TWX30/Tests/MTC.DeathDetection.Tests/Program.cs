using System.Reflection;
using MTC;
using TWXProxy.Core;

// No UI initialization, application lookup, live database, or network connections.
MethodInfo classify = typeof(MainWindow).GetMethod("IsNativeMombotShipDestroyedLine",
    BindingFlags.Static | BindingFlags.NonPublic)!;
int checks = 0;
foreach (string line in new[]
{
    "You Have Died...",
    "You have died...",
    "YOU HAVE DIED...",
    "You Have Died...\r",
    "You will have to start over from scratch!",
    "You rush to an escape pod and abandon ship...",
    "Your Scout Marauder has been destroyed!"
})
    Check((bool)classify.Invoke(null, [line])!, "Native detector missed: " + line);

string[] notDeaths =
[
    "R teammate You Have Died...",
    "F teammate You Have Died...",
    "'You Have Died...",
    "> You Have Died...",
    "Beacon  : You Have Died...",
    "Command [TL=00:00:00]:[3205] (?=Help)? : You Have Died...",
    "You Have Died..",
    "You Have Died",
    ""
];
foreach (string line in notDeaths)
    Check(!(bool)classify.Invoke(null, [line])!, "Native detector accepted spoof/fragment: " + line);

string watcher = Environment.GetEnvironmentVariable("MOMBOT_WATCHER_SOURCE") ??
    "/Users/mosleym/tw2002/mombot/mombot5.0/source/startups/watcher.ts";
foreach (bool prepared in new[] { false, true })
{
    string root = Path.Combine(Path.GetTempPath(), "mombot-death-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    string previousDirectory = Directory.GetCurrentDirectory();
    try
    {
        var context = new TwxRuntimeContext("mombot-death-test") { DebugMode = false };
        using var scope = GlobalModules.UseRuntimeContext(context);
        using var db = new ModDatabase();
        db.CreateDatabase(Path.Combine(root, "test.xdb"), new DataHeader { Sectors = 20 });
        context.ActiveDatabase = db;
        context.TWXDatabase = db;
        using var interpreter = new ModInterpreter { ProgramDir = root, ScriptDirectory = root };
        context.ActiveInterpreter = interpreter;
        context.TWXInterpreter = interpreter;
        string parent = Path.Combine(root, "mombot-test.ts");
        File.WriteAllText(parent, "pause\n");
        interpreter.LoadAtLabel(parent, true, string.Empty, s => s.PreferPreparedExecution = prepared);
        interpreter.LoadAtLabel(watcher, true, string.Empty, s => s.PreferPreparedExecution = prepared);
        foreach (string line in notDeaths)
        {
            interpreter.TextLineEvent(line, false);
            Check(!context.CurrentGameVars.ContainsKey("$BOT~ISSHIPDESTROYED"),
                "Watcher set death flag for spoof/fragment: " + line);
        }
        interpreter.TextLineEvent("You Have Died...", false);
        Check(context.CurrentGameVars.TryGetValue("$BOT~ISSHIPDESTROYED", out string? dead) && dead == "1",
            "Watcher did not persist death flag");
        Check(context.CurrentGameVars.TryGetValue("$BOT~DO_NOT_RESUSCITATE", out string? dnr) && dnr == "1",
            "Watcher did not suppress resuscitation");
        Check(context.CurrentGameVars.TryGetValue("$BOT~DORELOG", out string? relog) && relog == "0",
            "Watcher did not disable relog");
        Check(context.CurrentGameVars.TryGetValue("$DORELOG", out string? bareRelog) && bareRelog == "0",
            "Watcher did not disable relog alias");
        Check(interpreter.GetScript(0) == null, "Watcher left scripts running: " +
            string.Join(", ", ProxyGameOperations.GetRunningScripts(interpreter).Select(s => s.Reference)));
    }
    finally
    {
        Directory.SetCurrentDirectory(previousDirectory);
        Directory.Delete(root, true);
    }
}
Console.WriteLine($"PASS {checks} death detection and watcher replay checks; no live connections or UI.");

void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
}
