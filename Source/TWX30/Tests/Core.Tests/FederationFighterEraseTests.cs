using TWXProxy.Core;

static class FederationFighterEraseTests
{
    const int Target = 24980;
    const string Notice = "The Federation We destroyed your Corp's 1000000 fighters in sector 24980.";

    public static void ClearsAndPersists()
    {
        using var f = DatabaseFixture.Create(30000);
        Seed(f.Database, Target);
        Seed(f.Database, Target + 1);
        f.Database.SetSectorVar(2, "FIG_COUNT", "2");
        new AutoRecorder().RecordLine(Notice);
        AssertCleared(f.Database);
        Assert(f.Database.GetSectorVar(2, "FIG_COUNT") == "1", "Incorrect FIG_COUNT");
        Assert(f.Database.GetSector(Target + 1)!.Fighters.Quantity == 1000000, "Changed another sector");
        var script = new ScriptRef();
        Assert(script.GetSysConst(script.FindSysConst("SECTOR.FIGS.QUANTITY")).Read([Target.ToString()]) == "0", "Script still sees cached fighters");
        Assert(script.GetSysConst(script.FindSysConst("SECTOR.FIGS.OWNER")).Read([Target.ToString()]) == "", "Script still sees owner");
        f.Database.SaveDatabase();
        using var reopened = new ModDatabase();
        reopened.OpenDatabase(f.DatabasePath);
        AssertCleared(reopened);
    }

    public static void StaleAndRepeated()
    {
        using var f = DatabaseFixture.Create(30000);
        Seed(f.Database, Target);
        f.Database.SetSectorVar(Target, "FIGSEC", "0");
        f.Database.SetSectorVar(2, "FIG_COUNT", "7");
        var recorder = new AutoRecorder();
        recorder.RecordLine(Notice);
        recorder.RecordLine(Notice);
        AssertCleared(f.Database);
        Assert(f.Database.GetSectorVar(2, "FIG_COUNT") == "7", "Duplicate notice changed FIG_COUNT");
    }

    public static void IgnoresUnrelated()
    {
        using var f = DatabaseFixture.Create(30000);
        Seed(f.Database, Target);
        f.Database.SetSectorVar(2, "FIG_COUNT", "1");
        var recorder = new AutoRecorder();
        foreach (string line in new[] { "R player " + Notice, "P player " + Notice, "S: " + Notice,
            "The Federation We destroyed your Corp's 100 mines in sector 24980.",
            "The Federation We destroyed your Corp's fighters in sector 0.",
            "The Federation We destroyed your Corp's fighters in sector 30001.",
            "The Federation We destroyed your Corp's fighters in sector invalid." })
            recorder.RecordLine(line);
        Assert(f.Database.GetSector(Target)!.Fighters.Quantity == 1000000, "Unrelated message erased fighters");
        Assert(f.Database.GetSectorVar(Target, "FIGSEC") == "1", "Unrelated message erased FIGSEC");
        recorder.RecordLine("Ferrengi Darus destroyed 1 of your fighters in sector 24980");
        Assert(f.Database.GetSector(Target)!.Fighters.Quantity == 999999, "Partial combat loss no longer works");
    }

    static void Seed(ModDatabase db, int number)
    {
        var sector = db.GetSector(number)!;
        sector.Fighters.Quantity = 1000000;
        sector.Fighters.Owner = "belong to your Corp";
        sector.Fighters.FigType = FighterType.Defensive;
        db.SaveSector(sector);
        db.SetSectorVar(number, "FIGSEC", "1");
    }

    static void AssertCleared(ModDatabase db)
    {
        var figs = db.GetSector(Target)!.Fighters;
        Assert(figs.Quantity == 0 && figs.Owner == "" && figs.FigType == FighterType.None, "Cached fighter details not cleared");
        Assert(db.GetSectorVar(Target, "FIGSEC") == "0", "FIGSEC not cleared");
        Assert(db.GetSectorVar(Target, "MSLSEC") == "1", "MSLSEC not recorded");
    }

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
