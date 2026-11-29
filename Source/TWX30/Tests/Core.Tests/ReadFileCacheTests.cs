using System.Diagnostics;
using System.Reflection;
using System.Text;
using TWXProxy.Core;

internal static class ReadFileCacheTests
{
    private delegate CmdAction Command(object script, CmdParam[] parameters);
    private static readonly Command ReadCommand = typeof(ScriptRef)
        .GetMethod("CmdRead", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Command>();
    private static readonly Command WriteCommand = typeof(ScriptRef)
        .GetMethod("CmdWrite", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Command>();
    private static readonly object Caller = new();

    public static void Semantics()
    {
        using var fixture = new Fixture();
        string file = Path.Combine(fixture.Directory, "bytes.txt");
        File.WriteAllBytes(file, [0xE9, 0xFF, 0x0D, 0x0A, 0x0A, 0x91, 0x0A, (byte)'z']);
        Check(Read(file, 1) == "\u00e9\u00ff", "READ changed legacy high bytes");
        Check(Read(file, 2) == "", "READ lost an empty line");
        Check(Read(file, 3) == "\u0091", "READ changed a legacy control byte");
        Check(Read(file, 4) == "z", "READ lost an unterminated final line");
        foreach (int line in new[] { -1, 0, 5 })
            Check(Read(file, line) == "EOF", "READ changed out-of-range behavior");
        Check(Read(Path.Combine(fixture.Directory, "missing.txt"), 1) == "EOF", "Missing file did not return EOF");
        Check(Read(fixture.Directory, 1) == "EOF", "Directory did not return EOF");
        File.WriteAllText(file, "");
        Check(Read(file, 1) == "EOF", "Empty file did not return EOF");
    }

    public static void ReuseAndInvalidation()
    {
        using var fixture = new Fixture();
        string file = Path.Combine(fixture.Directory, "first.txt");
        string other = Path.Combine(fixture.Directory, "second.txt");
        DateTime stamp = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.WriteAllText(file, "old\n");
        File.SetLastWriteTimeUtc(file, stamp);
        Check(Read(file, 1) == "old", "Initial read failed");
        string[] first = CachedLines(fixture.Context);
        Check(Read(file, 2) == "EOF", "Past-end result changed");
        Check(ReferenceEquals(first, CachedLines(fixture.Context)), "Unchanged file was reloaded");

        File.WriteAllText(file, "new\n");
        File.SetLastWriteTimeUtc(file, stamp.AddSeconds(2));
        Check(Read(file, 1) == "new", "Same-length edit with a new timestamp was missed");
        Check(!ReferenceEquals(first, CachedLines(fixture.Context)), "Timestamp change retained stale data");

        stamp = File.GetLastWriteTimeUtc(file);
        WriteCommand(Caller, [new CmdParam { Value = file }, new CmdParam { Value = "tail" }]);
        File.SetLastWriteTimeUtc(file, stamp);
        Check(Read(file, 2) == "tail", "Append with unchanged timestamp was missed");

        File.WriteAllText(other, "other\n");
        Check(Read(other, 1) == "other", "Switching filenames returned stale data");
        Check(Read(file, 1) == "new", "Switching back to the first file failed");
        string[] beforeDelete = CachedLines(fixture.Context);
        long length = new FileInfo(file).Length;
        File.Delete(file);
        Check(Read(file, 1) == "EOF", "Deleted file returned cached data");
        Check(CachedLines(fixture.Context).Length == 0, "Deleted file contents stayed retained");
        File.WriteAllText(file, new string('x', (int)length));
        File.SetLastWriteTimeUtc(file, stamp);
        Check(Read(file, 1) == new string('x', (int)length), "Recreated file with old metadata returned stale data");
        Check(!ReferenceEquals(beforeDelete, CachedLines(fixture.Context)), "Recreated file reused deleted contents");

        string renamed = Path.Combine(fixture.Directory, "renamed.txt");
        File.Move(file, renamed);
        Check(Read(file, 1) == "EOF" && Read(renamed, 1).StartsWith('x'), "Rename was not reflected");
    }

    public static void BoundedAndIsolated()
    {
        using var fixture = new Fixture();
        string file = Path.Combine(fixture.Directory, "first.txt");
        string other = Path.Combine(fixture.Directory, "second.txt");
        File.WriteAllText(file, "first\n");
        File.WriteAllText(other, "second\n");
        Read(file, 1);
        string[] first = CachedLines(fixture.Context);
        var secondContext = new TwxRuntimeContext("second-read-test");
        using (GlobalModules.UseRuntimeContext(secondContext))
        {
            Check(Read(file, 1) == "first", "Second session failed to read");
            Check(!ReferenceEquals(first, CachedLines(secondContext)), "Read cache leaked between game sessions");
        }
        Read(file, 1);
        Check(ReferenceEquals(first, CachedLines(fixture.Context)), "Another session evicted this session's cache");
        Read(other, 1);
        Check(CachedLines(fixture.Context).SequenceEqual(new[] { "second" }), "Cache did not switch files");
        Read(file, 1);
        Check(!ReferenceEquals(first, CachedLines(fixture.Context)), "Cache retained more than the last file");
        Parallel.For(0, 500, _ =>
        {
            using var scope = GlobalModules.UseRuntimeContext(fixture.Context);
            Check(Read(file, 1) == "first", "Concurrent read returned incorrect contents");
        });
    }

    public static void Execute(bool prepared)
    {
        using var fixture = new Fixture();
        string file = Path.Combine(fixture.Directory, "input.txt");
        File.WriteAllText(file, "first\nsecond\n");
        string scriptPath = Path.Combine(fixture.Directory, "read-test.ts");
        File.WriteAllText(scriptPath, $"""
            read "{file}" $value 2
            savevar $value
            write "{file}" "third"
            read "{file}" $appended 3
            savevar $appended
            read "{file}" $pastend 4
            savevar $pastend
            halt
            """);
        using var interpreter = new ModInterpreter
        {
            RuntimeContext = fixture.Context, ProgramDir = fixture.Directory, ScriptDirectory = fixture.Directory
        };
        fixture.Context.ActiveInterpreter = interpreter;
        fixture.Context.TWXInterpreter = interpreter;
        interpreter.LoadAtLabel(scriptPath, true, "", s => s.PreferPreparedExecution = prepared);
        Check(fixture.Context.CurrentGameVars["$value"] == "second", "VM READ result changed");
        Check(fixture.Context.CurrentGameVars["$appended"] == "third", "VM READ did not see WRITE");
        Check(fixture.Context.CurrentGameVars["$pastend"] == "EOF", "VM EOF result changed");
        Check(interpreter.Count == 0, "VM script did not complete");
    }

    public static void SequentialWorkload()
    {
        using var fixture = new Fixture();
        string file = Path.Combine(fixture.Directory, "sorted-sectors.txt");
        File.WriteAllLines(file, Enumerable.Range(1, 30_000).Select(i => $"{i}  27"));
        Check(Read(file, 1) == "1  27", "Warm-up failed");
        string[] first = CachedLines(fixture.Context);
        var value = new VarParam { Name = "$line" };
        var lineNumber = new CmdParam { Value = "1" };
        CmdParam[] parameters = [new CmdParam { Value = file }, value, lineNumber];
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        for (int i = 1; i <= 30_000; i++)
        {
            lineNumber.DecValue = i;
            ReadCommand(Caller, parameters);
        }
        clock.Stop();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(value.Value == "30000  27", "Sequential reads ended on the wrong line");
        Check(ReferenceEquals(first, CachedLines(fixture.Context)), "Sequential reads reloaded the file");
        Check(allocated < 64 * 1024 * 1024, $"Sequential READ allocated {allocated:N0} bytes");
        Console.WriteLine($"READ benchmark: 30,000 lines in {clock.Elapsed.TotalMilliseconds:N0} ms; {allocated:N0} bytes allocated");
    }

    private static string Read(string file, int line)
    {
        var value = new VarParam { Name = "$line" };
        ReadCommand(Caller, [new CmdParam { Value = file }, value, new CmdParam { DecValue = line }]);
        return value.Value;
    }

    private static string[] CachedLines(TwxRuntimeContext context)
    {
        object caches = typeof(ScriptRef).GetField("ReadFileCaches", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;
        object?[] args = [context, null];
        Check((bool)caches.GetType().GetMethod("TryGetValue")!.Invoke(caches, args)!, "Cache was not created");
        return (string[])args[1]!.GetType().GetField("Lines")!.GetValue(args[1])!;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "twx-read-cache-" + Guid.NewGuid().ToString("N"));
        public TwxRuntimeContext Context { get; } = new("read-cache-test") { DebugMode = false };
        private readonly string previousDirectory = System.IO.Directory.GetCurrentDirectory();
        private readonly IDisposable scope;

        public Fixture()
        {
            System.IO.Directory.CreateDirectory(Directory);
            scope = GlobalModules.UseRuntimeContext(Context);
        }

        public void Dispose()
        {
            scope.Dispose();
            System.IO.Directory.SetCurrentDirectory(previousDirectory);
            System.IO.Directory.Delete(Directory, true);
        }
    }
}
