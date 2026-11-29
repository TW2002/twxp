using System.Diagnostics;
using System.Text.Json;
using TWXProxy.Core;

internal static class PlanetTreasuryTests
{
    public static void PersistenceAndHelper()
    {
        using var f = DatabaseFixture.Create();
        var r = new AutoRecorder();
        r.RecordLine("Planet #38 in sector 1009: Home");
        r.RecordLine("Planet has a level 6 Citadel, treasury contains 1,414,593,112,947 credits.");
        Assert(f.Database, 38, 1_414_593_112_947);
        r.RecordLine("Planet #374 in sector 2000: Zero");
        r.RecordLine("Planet has a level 6 Citadel, treasury contains 0 credits.");
        f.Database.SavePlanet(new Planet { Id = 375, Name = "Unknown", LastSector = 2000 });
        f.Database.SavePlanet(new Planet { Id = 376, Name = "Maximum", LastSector = 2000, Treasury = long.MaxValue });
        f.Database.SavePlanet(new Planet { Id = 38, FuelOre = 1234 });
        f.Database.SaveDatabase();
        f.Database.OpenDatabase(f.DatabasePath);
        Assert(f.Database, 38, 1_414_593_112_947); Assert(f.Database, 374, 0);
        Assert(f.Database, 375, -1); Assert(f.Database, 376, long.MaxValue);
        if (f.Database.DBHeader.Version != 20) throw new InvalidOperationException("Treasury XDB version was not saved.");

        using var all = Query(f.DatabasePath, "query", "planets", "--fields", "id,treasury,treasury_known", "--json");
        var rows = all.RootElement.EnumerateArray().ToDictionary(p => p.GetProperty("id").GetInt32());
        if (rows[376].GetProperty("treasury").GetInt64() != long.MaxValue ||
            !rows[374].GetProperty("treasury_known").GetBoolean() || rows[375].GetProperty("treasury_known").GetBoolean())
            throw new InvalidOperationException("Query helper lost Int64 precision or unknown/zero distinction.");
        using var filtered = Query(f.DatabasePath, "query", "planets", "--where", "treasury>0", "--where", "sector!=1009", "--json");
        if (filtered.RootElement.GetArrayLength() != 1 || filtered.RootElement[0].GetProperty("id").GetInt32() != 376)
            throw new InvalidOperationException("Treasury query did not filter exact balances and sectors.");
        using var maximum = Query(f.DatabasePath, "planets", "--max-treasury", "0", "--json");
        if (maximum.RootElement.GetArrayLength() != 1 || maximum.RootElement[0].GetProperty("id").GetInt32() != 374)
            throw new InvalidOperationException("Unknown treasury matched a known-zero filter.");
    }

    public static void LandingsAndTransfers()
    {
        using var f = DatabaseFixture.Create();
        var r = new AutoRecorder();
        r.RecordLine("Command [TL=00:00:00]:[1009] (?=Help)? : L");
        r.RecordLine("<Preparing ship to land on planet surface>");
        r.ProcessPrompt("Land on which planet <Q to abort> ? 38");
        r.RecordLine("Land on which planet <Q to abort> ? 38");
        r.RecordLine("Landing sequence engaged...");
        r.RecordLine("Landing sequence engaged...");
        r.RecordLine("Citadel treasury contains 1,414,593,112,947 credits.");
        Assert(f.Database, 38, 1_414_593_112_947);
        r.RecordLine("You have 0 credits, and the Treasury has 1,414,593,112,947");
        r.RecordLine("You have 999,999,999 credits, and the Treasury has 1,413,593,112,948");
        Assert(f.Database, 38, 1_413_593_112_948);
        r.RecordLine("Computer command [TL=00:00:00]:[1009] (?=Help)? Q");
        r.RecordLine("You have 0 credits, and the Treasury has 1,414,593,112,947");
        Assert(f.Database, 38, 1_414_593_112_947);
        r.RecordLine("Blasting off from Home");
        r.RecordLine("Command [TL=00:00:00]:[1009] (?=Help)? : L");
        r.RecordLine("Land on which planet <Q to abort> ? 383");
        r.RecordLine("Landing sequence engaged...");
        r.RecordLine("Citadel treasury contains 5,758 credits.");
        r.RecordLine("You have 5,758 credits, and the Treasury has 0");
        Assert(f.Database, 383, 0); Assert(f.Database, 38, 1_414_593_112_947);
    }

    public static void InvalidAndUnattributed()
    {
        using var f = DatabaseFixture.Create();
        var r = new AutoRecorder();
        r.RecordLine("Citadel treasury contains 99 credits.");
        if (f.Database.GetAllPlanets().Any()) throw new InvalidOperationException("Unattributed treasury created a planet.");
        r.RecordLine("Planet #38 in sector 1009: Home");
        r.RecordLine("Planet has a level 6 Citadel, treasury contains 123 credits.");
        foreach (string invalid in new[] { "-1", "garbage", "", "9,223,372,036,854,775,808", "12.5" })
            r.RecordLine($"Citadel treasury contains {invalid} credits.");
        r.RecordLine("R Enemy Citadel treasury contains 999 credits.");
        r.RecordLine("S: You have 0 credits, and the Treasury has 999");
        Assert(f.Database, 38, 123);
        r.RecordLine("<Preparing ship to land on planet surface>");
        r.RecordLine("Land on which planet <Q to abort> ? 383");
        r.RecordLine("That planet is not in this sector!");
        r.RecordLine("Citadel treasury contains 999 credits.");
        Assert(f.Database, 38, 123);
        if (f.Database.GetPlanet(383) != null) throw new InvalidOperationException("Failed landing created a planet.");
        r.RecordLine("Command [TL=00:00:00]:[1009] (?=Help)? :");
        r.RecordLine("Landing sequence engaged...");
        r.RecordLine("Citadel treasury contains 999 credits.");
        Assert(f.Database, 38, 123);
        r.RecordLine("Planet #38 in sector 1009: Home");
        r.ResetState();
        r.RecordLine("Citadel treasury contains 999 credits.");
        Assert(f.Database, 38, 123);
    }

    public static void ScansPreserveTreasury()
    {
        using var f = DatabaseFixture.Create();
        f.Database.SavePlanet(new Planet { Id = 688, Name = ".", LastSector = 46, Owner = "belong to your Corp", Treasury = 1_414_593_112_947 });
        var r = new AutoRecorder();
        r.RecordLine("Corporate Planet Scan");
        r.RecordLine("    46   #688  .                        Class E, Striking Distanc     Level 6");
        r.RecordLine("   200   (12M)          12T    0    0  925T     0     0        20T          0");
        r.RecordLine("======   ============  ==== ==== ==== ===== ===== ===== ========== ==========");
        Assert(f.Database, 688, 1_414_593_112_947);
        r.RecordLine("Command [TL=00:00:00]:[46] (?=Help)? : L");
        r.RecordLine("Registry# and Planet Name                    Citadel RLvl Fighters QCanRLvl Cls");
        r.RecordLine("   < 688> .                                  Level 6   0%      2M    100%    E");
        r.RecordLine("Land on which planet <Q to abort> ? Q");
        Assert(f.Database, 688, 1_414_593_112_947);
    }

    public static void LegacyDatabases()
    {
        using var f = DatabaseFixture.Create();
        foreach (int version in new[] { 18, 19 })
        {
            string copy = Path.Combine(Path.GetDirectoryName(f.DatabasePath)!, $"v{version}.xdb");
            File.Copy(Path.Combine(Root(), "twxdb-assistant", "tests", "Fixtures", "Xdb", $"v{version}.xdb"), copy);
            f.Database.OpenDatabase(copy);
            Assert(f.Database, 22, -1); Assert(f.Database, 23, -1);
            f.Database.SavePlanet(new Planet { Id = 22, Treasury = 1_414_593_112_947 });
            f.Database.SaveDatabase(); f.Database.OpenDatabase(copy);
            Assert(f.Database, 22, 1_414_593_112_947); Assert(f.Database, 23, -1);
        }
    }

    private static void Assert(ModDatabase db, int id, long expected)
    {
        long? actual = db.GetPlanet(id)?.Treasury;
        if (actual != expected) throw new InvalidOperationException($"Planet {id}: expected treasury {expected}, got {actual}.");
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Source", "Tools", "twxdb-query.py"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Cannot locate query helper.");
    }

    private static JsonDocument Query(string path, params string[] args)
    {
        var start = new ProcessStartInfo("python3") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(Root(), "Source", "Tools", "twxdb-query.py"));
        start.ArgumentList.Add("--xdb"); start.ArgumentList.Add(path);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd(), error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(error);
        return JsonDocument.Parse(output);
    }
}
