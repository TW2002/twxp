using System.Text;
using TWXProxy.Core;

static class PortConstructionTests
{
    private const string Success = "For building this Starport, you receive 7 experience point(s).";

    public static void CimZeroStockMarksConstruction()
    {
        using var fixture = DatabaseFixture.Create();
        var script = new ScriptRef();
        var cases = new (string Products, byte Before, byte Expected)[]
        {
            ("0 0% - 0 0% - 0 0%", 0, 1),
            ("-0 0% 0 0% -0 0%", 0, 1),
            ("0 0% - 0 0% - 0 0%", 7, 7),
            ("0 0% - 0 0% - 0 0%", 1, 1),
            ("0 100% - 0 0% - 0 0%", 0, 0),
            ("0 0% - 0 100% - 0 0%", 0, 0),
            ("0 0% - 0 0% - 0 100%", 0, 0),
            ("0 0% - 0 100% - 0 0%", 7, 7),
            ("1 0% - 0 0% - 0 0%", 1, 0),
            ("0 0% - 1 0% - 0 0%", 7, 0),
            ("0 0% - 0 0% - 1 0%", 1, 0),
            ("0 0% - invalid 0% - 0 0%", 0, 0),
            ("0 0% - 0 0%", 0, 0),
        };
        for (int i = 0; i < cases.Length; i++)
        {
            int number = 401 + i;
            var sector = fixture.Database.GetSector(number)!;
            sector.SectorPort = new Port { Name = "Known Port", ClassIndex = 4, BuildTime = cases[i].Before };
            fixture.Database.SaveSector(sector);
            var recorder = new AutoRecorder();
            recorder.RecordLine(":");
            recorder.RecordLine($" {number} {cases[i].Products}");
            var port = fixture.Database.GetSector(number)!.SectorPort!;
            string visibleDays = script.GetSysConst(script.FindSysConst("PORT.BUILDTIME")).Read([number.ToString()]);
            if (port.BuildTime != cases[i].Expected || visibleDays != cases[i].Expected.ToString() ||
                port.ClassIndex != 4 || port.Name != "Known Port")
                throw new InvalidOperationException($"Incorrect CIM construction inference for case {i}: {visibleDays}.");
            recorder.RecordLine(": ENDINTERROG");
        }

        var fresh = new AutoRecorder();
        fresh.RecordLine(":");
        fresh.RecordLine(" 450 0 0% - 0 0% - 0 0%");
        fresh.RecordLine(": ENDINTERROG");
        if (fixture.Database.GetSector(450)!.SectorPort is not { BuildTime: 1, ClassIndex: 3, Dead: false })
            throw new InvalidOperationException("New CIM-only port was not marked under construction.");

        var comms = fixture.Database.GetSector(451)!;
        comms.SectorPort = new Port { Name = "Open Port", ClassIndex = 3 };
        fixture.Database.SaveSector(comms);
        var radio = new AutoRecorder();
        radio.RecordLine(":");
        radio.RecordLine("R player 451 0 0% - 0 0% - 0 0%");
        radio.RecordLine(": ENDINTERROG");
        if (fixture.Database.GetSector(451)!.SectorPort!.BuildTime != 0)
            throw new InvalidOperationException("A radio message marked a port under construction.");

        var display = new AutoRecorder();
        display.RecordLine("Sector  : 450 in uncharted space.");
        display.RecordLine("Ports   : Actual Port, Class 3 (SBB)");
        display.RecordLine("           (Under Construction - 6 days left)");
        if (fixture.Database.GetSector(450)!.SectorPort!.BuildTime != 6)
            throw new InvalidOperationException("Sector display did not replace the inferred construction marker.");
        display.RecordLine("Warps to Sector(s) :  401");
        display.RecordLine(":");
        display.RecordLine(" 450 0 0% - 0 0% - 0 0%");
        display.RecordLine(": ENDINTERROG");
        if (fixture.Database.GetSector(450)!.SectorPort!.BuildTime != 6)
            throw new InvalidOperationException("Repeated zero-stock CIM replaced known construction days.");

        fixture.Database.SaveDatabase();
        using var reopened = new ModDatabase();
        reopened.OpenDatabase(fixture.DatabasePath);
        for (int i = 0; i < cases.Length; i++)
            if (reopened.GetSector(401 + i)!.SectorPort!.BuildTime != cases[i].Expected)
                throw new InvalidOperationException($"Inferred construction state did not persist for case {i}.");
        if (reopened.GetSector(450)!.SectorPort!.BuildTime != 6)
            throw new InvalidOperationException("Observed construction days did not persist.");
    }

    public static void CimProductsClearConstruction()
    {
        using var fixture = DatabaseFixture.Create();
        var cases = new (string Products, bool Open)[]
        {
            ("1000 100% - 1000 100% - 1000 100%", true),
            ("1 0% - 0 0% - 0 0%", true),
            ("0 0% - 1 0% - 0 0%", true),
            ("0 0% - 0 0% - 1 0%", true),
            ("-1 0% 0 0% 0 0%", true),
            ("0 0% -65530 100% 0 0%", true),
            ("0 0% - 0 0% - 0 0%", false),
            ("0 100% - 0 100% - 0 100%", false),
            ("1 101% - 0 0% - 0 0%", false),
            ("1000 100% - invalid 0% - 0 0%", false),
            ("1000 100% - 0 0%", false),
        };
        var scriptRef = new ScriptRef();
        for (int i = 0; i < cases.Length; i++)
        {
            int number = 401 + i;
            SectorData sector = fixture.Database.GetSector(number)!;
            sector.SectorPort = new Port { Name = "Known Port", ClassIndex = 3, BuildTime = 5 };
            fixture.Database.SaveSector(sector);
            var recorder = new AutoRecorder();
            recorder.RecordLine(":");
            recorder.RecordLine($" {number} {cases[i].Products}");
            // Inspect before ENDINTERROG: scripts must see the correction on this row.
            Port port = fixture.Database.GetSector(number)!.SectorPort!;
            int expected = cases[i].Open ? 0 : 5;
            if (port.BuildTime != expected || port.Name != "Known Port" || port.ClassIndex != 3)
                throw new InvalidOperationException($"CIM construction state incorrect for case {i}: {port.BuildTime}.");
            string build = scriptRef.GetSysConst(scriptRef.FindSysConst("PORT.BUILDTIME")).Read([number.ToString()]);
            if (build != expected.ToString())
                throw new InvalidOperationException($"PORT.BUILDTIME did not update immediately for case {i}.");
            recorder.RecordLine(": ENDINTERROG");
        }

        SectorData comms = fixture.Database.GetSector(450)!;
        comms.SectorPort = new Port { Name = "Construction", ClassIndex = 3, BuildTime = 8 };
        fixture.Database.SaveSector(comms);
        var commRecorder = new AutoRecorder();
        commRecorder.RecordLine(":");
        commRecorder.RecordLine("R player 450 1000 100% - 1000 100% - 1000 100%");
        commRecorder.RecordLine(": ENDINTERROG");
        if (fixture.Database.GetSector(450)!.SectorPort!.BuildTime != 8)
            throw new InvalidOperationException("A radio message cleared construction state.");

        fixture.Database.SaveDatabase();
        using var reopened = new ModDatabase();
        reopened.OpenDatabase(fixture.DatabasePath);
        for (int i = 0; i < cases.Length; i++)
            if (reopened.GetSector(401 + i)!.SectorPort!.BuildTime != (cases[i].Open ? 0 : 5))
                throw new InvalidOperationException($"CIM construction correction did not persist for case {i}.");
        if (reopened.GetSector(450)!.SectorPort!.BuildTime != 8)
            throw new InvalidOperationException("Unchanged construction state did not persist.");
    }

    public static void RecordsAndPersists()
    {
        using var fixture = DatabaseFixture.Create();
        var recorder = new AutoRecorder();
        string[] types = ["BBS", "BSB", "SBB", "SSB", "SBS", "BSS", "SSS", "BBB"];
        for (byte portClass = 1; portClass <= 8; portClass++)
        {
            int number = 400 + portClass;
            SectorData sector = fixture.Database.GetSector(number)!;
            sector.SectorPort = new Port { Name = "Old port", ClassIndex = 8, Dead = true };
            sector.SectorPort.ProductAmount[ProductType.Equipment] = 65000;
            fixture.Database.SaveSector(sector);
            recorder.ProcessPrompt($"Command [TL=00:00:00]:[{number}] (?=Help)? : O");
            Begin(recorder, portClass, portClass + 1);
            if (portClass % 2 == 0)
                recorder.RecordLine($"What do you want to name this StarPort? New port {portClass}");
            else
            {
                recorder.RecordLine("What do you want to name this StarPort?");
                recorder.RecordLine("[---------------------------------------]");
                recorder.RecordLine($"New port {portClass}");
            }
            if (!fixture.Database.GetSector(number)!.SectorPort!.Dead)
                throw new InvalidOperationException("Name entry alone must not commit construction.");
            recorder.RecordLine(Success);
            AssertPort(fixture.Database, number, portClass, portClass + 1, $"New port {portClass}", types[portClass - 1]);
            recorder.RecordLine(Success);
            recorder.ProcessPrompt($"Command [TL=00:00:00]:[{number}] (?=Help)? :");
        }

        fixture.Database.SaveDatabase();
        using var reopened = new ModDatabase();
        reopened.OpenDatabase(fixture.DatabasePath);
        for (byte portClass = 1; portClass <= 8; portClass++)
            AssertPort(reopened, 400 + portClass, portClass, portClass + 1, $"New port {portClass}", types[portClass - 1]);

        var scriptRef = new ScriptRef();
        string exists = scriptRef.GetSysConst(scriptRef.FindSysConst("PORT.EXISTS")).Read(["403"]);
        string build = scriptRef.GetSysConst(scriptRef.FindSysConst("PORT.BUILDTIME")).Read(["403"]);
        if (exists != "1" || build != "4")
            throw new InvalidOperationException($"Script port constants did not update: exists={exists}, build={build}.");
    }

    public static void CancelledAndIncomplete()
    {
        using var fixture = DatabaseFixture.Create();
        var recorder = new AutoRecorder();
        recorder.RecordLine(Success);
        recorder.RecordLine("Command [TL=00:00:00]:[401] (?=Help)? : O");
        recorder.RecordLine("<Construct Starbase>");
        recorder.RecordLine("There are no more ports allowed in the game.");
        recorder.RecordLine("Command [TL=00:00:00]:[401] (?=Help)? :");
        recorder.RecordLine(Success);
        foreach (int portClass in new[] { 0, 3, 9 })
        {
            recorder.RecordLine("Command [TL=00:00:00]:[401] (?=Help)? : O");
            Begin(recorder, portClass, 8);
            recorder.RecordLine("Do you want to initiate construction on this port? No");
            recorder.RecordLine("Command [TL=00:00:00]:[401] (?=Help)? :");
            recorder.RecordLine(Success);
        }
        recorder.RecordLine("Command [TL=00:00:00]:[401] (?=Help)? : O");
        Begin(recorder, 3, 8);
        recorder.RecordLine(Success);
        if (fixture.Database.GetSector(401)!.SectorPort != null)
            throw new InvalidOperationException("A cancelled or unnamed construction created a port.");
    }

    public static void CommsAndReset()
    {
        using var fixture = DatabaseFixture.Create();
        var recorder = new AutoRecorder();
        recorder.RecordLine("Command [TL=00:00:00]:[401] (?=Help)? : O");
        Begin(recorder, 3, 8);
        recorder.RecordLine("What do you want to name this StarPort?");
        recorder.RecordLine("[---------------------------------------]");
        recorder.RecordLine("R player <Construct Starbase>");
        recorder.RecordLine("R player For building this Starport, you receive 7 experience point(s).");
        recorder.RecordLine("Deployed Fighters Report Sector 450: Enemy's ship entered sector.");
        recorder.RecordLine("Limpet mine in 450 activated");
        recorder.RecordLine("Actual port name");
        recorder.RecordLine("S: For building this Starport, you receive 7 experience point(s).");
        if (fixture.Database.GetSector(401)!.SectorPort != null)
            throw new InvalidOperationException("A comm message confirmed construction.");
        recorder.RecordLine(Success);
        AssertPort(fixture.Database, 401, 3, 8, "Actual port name", "SBB");

        recorder.RecordLine("Command [TL=00:00:00]:[402] (?=Help)? : O");
        Begin(recorder, 7, 2);
        recorder.RecordLine("What do you want to name this StarPort? Interrupted port");
        recorder.ResetState("test disconnect");
        recorder.RecordLine("Command [TL=00:00:00]:[403] (?=Help)? :");
        recorder.RecordLine(Success);
        if (fixture.Database.GetSector(402)!.SectorPort != null || fixture.Database.GetSector(403)!.SectorPort != null)
            throw new InvalidOperationException("Construction state survived a disconnect.");
    }

    public static void ReplayCapturedRun()
    {
        string? path = Environment.GetEnvironmentVariable("TWX_PORT_CONSTRUCTION_REPLAY_LOG");
        if (string.IsNullOrEmpty(path))
            return;

        using var file = File.OpenRead(path);
        file.Seek(Math.Max(0, file.Length - 12000000), SeekOrigin.Begin);
        using var reader = new StreamReader(file, Encoding.Latin1);
        string text = reader.ReadToEnd();
        // Match just the filename suffix so the replay also works on other installations.
        string[] runs = text.Split("/modes/resource/makeports.cts", StringSplitOptions.None);
        if (runs.Length < 3)
            throw new InvalidOperationException("The capture does not contain two completed builder runs.");
        text = runs[^2];
        using var fixture = DatabaseFixture.Create(sectors: 30000);
        var recorder = new AutoRecorder();
        var created = new Dictionary<int, Port>();
        foreach (string line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            recorder.RecordLine(line);
            if (!line.StartsWith("For building this Starport, you receive ", StringComparison.Ordinal))
                continue;
            int sector = recorder.CurrentSector;
            Port port = fixture.Database.GetSector(sector)?.SectorPort
                ?? throw new InvalidOperationException($"Confirmed construction in {sector} was not recorded.");
            if (port.Dead || port.BuildTime == 0 || string.IsNullOrWhiteSpace(port.Name))
                throw new InvalidOperationException($"Incomplete construction record in {sector}.");
            created[sector] = port;
        }
        if (created.Count == 0)
            throw new InvalidOperationException("No successful builds replayed.");
        fixture.Database.SaveDatabase();
        using var reopened = new ModDatabase();
        reopened.OpenDatabase(fixture.DatabasePath);
        foreach ((int sector, Port expected) in created)
        {
            Port actual = reopened.GetSector(sector)!.SectorPort!;
            if (actual == null || actual.Name != expected.Name || actual.ClassIndex != expected.ClassIndex ||
                actual.BuildTime != expected.BuildTime || actual.Dead)
                throw new InvalidOperationException($"Replay record did not persist in {sector}.");
        }
        Console.WriteLine($"Replayed and persisted {created.Count} confirmed port constructions in a scratch database.");
    }

    private static void Begin(AutoRecorder recorder, int portClass, int days)
    {
        recorder.RecordLine("<Construct Starbase>");
        recorder.RecordLine($"Port Class {portClass} will require 48,000 credits.");
        recorder.RecordLine("A Planet capable of producing the following per day:");
        recorder.RecordLine($"80 units of Ore/day for {days} days");
        recorder.RecordLine($"160 units of Organics/day for {days} days");
        recorder.RecordLine($"160 units of Equipment/day for {days} days");
        recorder.RecordLine("Do you want to initiate construction on this port? Yes");
    }

    private static void AssertPort(ModDatabase database, int sector, int portClass, int days, string name, string type)
    {
        Port? port = database.GetSector(sector)?.SectorPort;
        if (port == null || port.Dead || port.Name != name || port.ClassIndex != portClass || port.BuildTime != days)
            throw new InvalidOperationException($"Incorrect port construction record in {sector}.");
        string actual = string.Concat(Enum.GetValues<ProductType>().Select(p => port.BuyProduct[p] ? "B" : "S"));
        if (actual != type || port.ProductAmount.Values.Any(n => n != 0) || port.ProductPercent.Values.Any(n => n != 0))
            throw new InvalidOperationException($"Incorrect product data for constructed port {sector}: {actual}.");
    }
}
