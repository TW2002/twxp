using TWXProxy.Core;

internal static class PlanetDisplayParityTests
{
    private static readonly string[] Names =
    [
        "Black Dragon Cave", "Gold Dragon Cave", "Green Dragon Cave", "Red Dragon Cave",
        "Leonis", "Virgon", "Saggitaron", "Caprica", "Aerilon"
    ];

    public static void ScanPreservesDisplay()
    {
        using var fixture = DatabaseFixture.Create(sectors: 10000);
        var recorder = new AutoRecorder();
        recorder.RecordLine("Sector  : 7771 in uncharted space.");
        for (int i = 0; i < Names.Length; i++)
            recorder.RecordLine($"{(i == 0 ? "Planets : " : "          ")}<<<< (C) {Names[i]} >>>> (Shielded)");
        recorder.RecordLine("Ships   : Colonial One [Owned by] defunct Corp, w/ 300,000 ftrs,");
        recorder.RecordLine("           (4 Dragons Ltd Red Dragon Avenger)");
        recorder.RecordLine("Fighters: 34,803,155 (Rogue Mercenaries) [Offensive]");
        recorder.RecordLine("Warps to Sector(s) :  8235 - 8250");
        recorder.RecordLine("Command [TL=00:00:00]:[8250] (?=Help)? : ");

        string[] expected = Names.Select(name => $"<<<< (C) {name} >>>> (Shielded)").ToArray();
        AssertDisplay(fixture.Database, 7771, expected);
        var scriptRef = new ScriptRef();
        string first = scriptRef.GetSysConst(scriptRef.FindSysConst("SECTOR.PLANETS")).Read(["7771", "1"]);
        if (first.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0] != "<<<<")
            throw new InvalidOperationException($"Ugrid would fail to detect the shielded planet: '{first}'.");
        if (fixture.Database.GetPlanetsInSector(7771).Any(p => p.Name.Contains("<<<<") || p.Shielded != true))
            throw new InvalidOperationException("Normalized planet records must remain separate from visible sector strings.");
        RunUgridShieldGuard(fixture.DatabasePath, prepared: true);
        RunUgridShieldGuard(fixture.DatabasePath, prepared: false);

        // Repeated scans and save/load must not remove markers or multiply sightings.
        fixture.Database.SaveDatabase();
        fixture.Database.OpenDatabase(fixture.DatabasePath);
        AssertDisplay(fixture.Database, 7771, expected);
    }

    public static void UpdatesPreserveDisplay()
    {
        using var fixture = DatabaseFixture.Create();
        fixture.Database.SavePlanet(new Planet { Id = 1, Name = ".", LastSector = 300, ObservedOrder = 1, Shielded = true });
        fixture.Database.SavePlanet(new Planet { Id = 2, Name = ".", LastSector = 300, ObservedOrder = 2, Shielded = false });
        var sector = fixture.Database.GetSector(300)!;
        sector.PlanetNames = ["<<<< (E) . >>>> (Shielded)", "(M) ."];
        fixture.Database.SaveSector(sector);
        fixture.Database.SavePlanet(new Planet { Id = 1, Name = ".", LastSector = 300, ObservedOrder = 1, Shielded = true, FuelOre = 123 });
        AssertDisplay(fixture.Database, 300, "<<<< (E) . >>>> (Shielded)", "(M) .");

        fixture.Database.SavePlanetSnapshotsBulk(
            [new Planet { Id = 1, Name = ".", LastSector = 300, ObservedOrder = 1, Shielded = true, FuelOre = 456 },
             new Planet { Id = 2, Name = ".", LastSector = 300, ObservedOrder = 2, Shielded = false, FuelOre = 789 }],
            new HashSet<int> { 1, 2 }, _ => false);
        AssertDisplay(fixture.Database, 300, "<<<< (E) . >>>> (Shielded)", "(M) .");
    }

    public static void OpenRepairsShieldMarkers()
    {
        using var fixture = DatabaseFixture.Create();
        var sector = new SectorData { Number = 300, PlanetNames = ["Black Dragon Cave (Shielded)", "(E) . (Shielded)", "(M) Plain"] };
        fixture.Database.SaveSector(sector);
        fixture.Database.SaveDatabase();
        fixture.Database.OpenDatabase(fixture.DatabasePath);
        AssertDisplay(fixture.Database, 300, "<<<< Black Dragon Cave >>>> (Shielded)", "<<<< (E) . >>>> (Shielded)", "(M) Plain");
    }

    public static void ShieldChangesAndFallback()
    {
        using var fixture = DatabaseFixture.Create();
        fixture.Database.SavePlanet(new Planet { Id = 1, Name = "Home", LastSector = 300, ObservedOrder = 1, Shielded = true });
        AssertDisplay(fixture.Database, 300, "<<<< Home >>>> (Shielded)");
        var sector = fixture.Database.GetSector(300)!;
        sector.PlanetNames = ["<<<< (E) Home >>>> (Shielded)"];
        fixture.Database.SaveSector(sector);
        fixture.Database.SavePlanet(new Planet { Id = 1, Name = "Home", LastSector = 300, ObservedOrder = 1, Shielded = false });
        AssertDisplay(fixture.Database, 300, "(E) Home");
        fixture.Database.SavePlanet(new Planet { Id = 1, Name = "Home", LastSector = 300, ObservedOrder = 1, Shielded = true });
        AssertDisplay(fixture.Database, 300, "<<<< (E) Home >>>> (Shielded)");
        sector.PlanetNames.Clear();
        fixture.Database.SaveSector(sector);
        AssertDisplay(fixture.Database, 300, "<<<< Home >>>> (Shielded)");
    }

    public static void ReorderingDoesNotDuplicate()
    {
        using var fixture = DatabaseFixture.Create();
        var db = fixture.Database;
        db.SavePlanet(new Planet { Id = 1, Name = "Home", LastSector = 300, ObservedOrder = 1, Shielded = true });
        db.SavePlanet(new Planet { Id = 2, Name = "Other", LastSector = 300, ObservedOrder = 2 });
        for (int i = 0; i < 3; i++)
        {
            db.SavePlanet(new Planet { Id = 1, Name = "Home", LastSector = 300, ObservedOrder = 2, Shielded = true });
            AssertDisplay(db, 300, "Other", "<<<< Home >>>> (Shielded)");
            db.SavePlanet(new Planet { Id = 1, Name = "Home", LastSector = 300, ObservedOrder = 1, Shielded = true });
            AssertDisplay(db, 300, "<<<< Home >>>> (Shielded)", "Other");
        }
        db.SaveDatabase();
        db.OpenDatabase(fixture.DatabasePath);
        AssertDisplay(db, 300, "<<<< Home >>>> (Shielded)", "Other");
    }

    public static void EmptyDisplayClearsInterleavedSightings()
    {
        using var fixture = DatabaseFixture.Create();
        var db = fixture.Database;
        var recorder = new AutoRecorder();
        db.SavePlanet(new Planet { Id = 1, Name = "Old", LastSector = 300, ObservedOrder = 1, Shielded = true });
        recorder.RecordLine("Sector  : 300 in uncharted space.");
        // A concurrent planet refresh must not override the completed live display.
        db.SavePlanet(new Planet { Id = 1, Name = "Old", LastSector = 300, ObservedOrder = 1, Shielded = true });
        recorder.RecordLine("Warps to Sector(s) :  301");
        recorder.RecordLine("Command [TL=00:00:00]:[300] (?=Help)? : ");
        AssertDisplay(db, 300);
        if (db.GetPlanetsInSector(300).Count != 0)
            throw new InvalidOperationException("Completed empty display retained a cached planet location.");

        // Identical names on two real planets are not duplicate cache entries.
        recorder.RecordLine("Sector  : 301 in uncharted space.");
        recorder.RecordLine("Planets : <<<< (E) . >>>> (Shielded)");
        recorder.RecordLine("          <<<< (E) . >>>> (Shielded)");
        recorder.RecordLine("Warps to Sector(s) :  300");
        recorder.RecordLine("Command [TL=00:00:00]:[300] (?=Help)? : ");
        AssertDisplay(db, 301, "<<<< (E) . >>>> (Shielded)", "<<<< (E) . >>>> (Shielded)");
        db.SaveDatabase();
        db.OpenDatabase(fixture.DatabasePath);
        AssertDisplay(db, 300);
        AssertDisplay(db, 301, "<<<< (E) . >>>> (Shielded)", "<<<< (E) . >>>> (Shielded)");
    }

    private static void AssertDisplay(ModDatabase db, int sector, params string[] expected)
    {
        var actual = db.GetPlanetNamesInSector(sector);
        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException($"Sector {sector}: expected [{string.Join("; ", expected)}], got [{string.Join("; ", actual)}].");
    }

    private static void RunUgridShieldGuard(string databasePath, bool prepared)
    {
        string directory = Path.GetDirectoryName(databasePath)!;
        string source = Path.Combine(directory, $"ugrid-guard-{prepared}.ts");
        string result = Path.Combine(directory, $"ugrid-guard-{prepared}.txt");
        File.WriteAllText(source, $$"""
            setvar $boomsec 7771
            setvar $avoidshieldedonly true
            setvar $containsshieldedplanet false
            setvar $i 1
            while ($i <= sector.planetcount[$boomsec])
                getword sector.planets[$boomsec][$i] $test 1
                if ($test = "<<<<")
                    setvar $containsshieldedplanet true
                end
                add $i 1
            end
            if ((($avoidshieldedonly = true) and ($containsshieldedplanet = false)) or (sector.planetcount[$boomsec] <= 0))
                write "{{result}}" "unsafe entry"
            else
                write "{{result}}" "blocked"
            end
            halt
            """);
        string previousDirectory = Directory.GetCurrentDirectory();
        try
        {
            using var interpreter = new ModInterpreter { ProgramDir = directory, ScriptDirectory = directory };
            interpreter.LoadAtLabel(source, true, string.Empty, script => script.PreferPreparedExecution = prepared);
            if (!File.Exists(result) || File.ReadAllText(result).Trim() != "blocked")
                throw new InvalidOperationException($"Ugrid's shielded-planet guard failed in {(prepared ? "prepared" : "legacy")} VM.");
        }
        finally
        {
            Directory.SetCurrentDirectory(previousDirectory);
        }
    }
}
