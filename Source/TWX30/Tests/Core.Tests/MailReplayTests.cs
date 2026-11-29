using TWXProxy.Core;

static class MailReplayTests
{
    public static void QuotesDoNotChangeState()
    {
        using var f = DatabaseFixture.Create(30);
        var db = f.Database;
        var target = db.GetSector(12)!;
        target.Fighters.Quantity = 500;
        target.Fighters.Owner = "belong to your Corp";
        target.Fighters.FigType = FighterType.Defensive;
        db.SaveSector(target);
        db.SetSectorVar(12, "FIGSEC", "1");
        db.SetSectorVar(2, "FIG_COUNT", "1");
        var recorder = new AutoRecorder();
        recorder.RecordLine("Command [TL=00:00:00]:[12] (?=Help)? : ");
        string[] events =
        [
            "zep destroyed 500 of your fighters in sector 12",
            "The Federation We destroyed your Corp's 500 fighters in sector 12.",
            "Your Corp's fighters in sector 12 lost 500 fighting off Ferrengi Darus.",
            "Deployed Fighters Report Sector 13: zep's RedRum entered sector.",
            "Limpet mine in 13 activated",
            "Your mines in 13 did 20 damage to zep",
            "Suddenly you're Busted!",
            "For getting caught your alignment went down by 1 point.",
            "(You suddenly remember that you were caught stealing here before)",
            "For your great trading you receive 100 experience points.",
            "Command [TL=00:00:00]:[13] (?=Help)? : ",
            "Planet #9 in sector 13: old planet",
            "You destroyed the Star Port!",
        ];
        foreach (string prefix in new[] { "> ", "  > ", ">" })
        foreach (string line in events)
        {
            recorder.RecordLine(prefix + line, "\u001b[32m" + prefix + line);
            recorder.ProcessPrompt(prefix + line, "\u001b[32m" + prefix + line);
        }
        recorder.RecordLine("Received from zep destroyed 500 of your fighters in sector 12");
        Assert(db.GetSector(12)!.Fighters.Quantity == 500, "Mail changed cached fighters");
        Assert(db.GetSectorVar(12, "FIGSEC") == "1", "Mail cleared FIGSEC");
        Assert(db.GetSectorVar(2, "FIG_COUNT") == "1", "Mail changed grid count");
        Assert(db.GetSectorVar(12, "BUSTED") != "1", "Mail recorded a bust");
        Assert(db.GetSectorVar(12, "FAKEBUST") != "1", "Mail recorded a fake bust");
        recorder.RecordLine("Suddenly you're Busted!");
        Assert(db.GetSectorVar(12, "BUSTED") == "1", "Quoted prompt changed live sector or suppressed later live bust");
        recorder.RecordLine("zep destroyed 1 of your fighters in sector 12");
        Assert(db.GetSector(12)!.Fighters.Quantity == 499, "Live loss no longer records after mail");
    }

    public static void LossReportsMustBeWholeLines()
    {
        using var f = DatabaseFixture.Create(30);
        var target = f.Database.GetSector(12)!;
        target.Fighters.Quantity = 500;
        target.Fighters.Owner = "belong to your Corp";
        target.Fighters.FigType = FighterType.Defensive;
        f.Database.SaveSector(target);
        f.Database.SetSectorVar(12, "FIGSEC", "1");
        var recorder = new AutoRecorder();
        foreach (string line in new[]
        {
            "Beacon  : zep destroyed 500 of your fighters in sector 12",
            "Ports   : zep destroyed 500 of your fighters in sector 12",
            "Command [TL=00:00:00]:[12] (?=Help)? : zep destroyed 500 of your fighters in sector 12",
            "zep destroyed 500 of your fighters in sector 12 is old mail",
            "zep destroyed invalid of your fighters in sector 12",
            "zep destroyed -5 of your fighters in sector 12",
        })
            recorder.RecordLine(line);
        Assert(f.Database.GetSector(12)!.Fighters.Quantity == 500, "Embedded or invalid loss changed cached fighters");
        Assert(f.Database.GetSectorVar(12, "FIGSEC") == "1", "Embedded or invalid loss changed FIGSEC");
        recorder.RecordLine("Ferrengi Darus destroyed 100 of your fighters in sector 12.");
        recorder.RecordLine("SubterFuge Bugi Fiemen destroyed 100 of your Corp's fighters in sector 12");
        Assert(f.Database.GetSector(12)!.Fighters.Quantity == 300, "Multi-word live attackers failed");
        recorder.RecordLine("zep destroyed 1,000 of your fighters in sector 12");
        Assert(f.Database.GetSector(12)!.Fighters.Quantity == 0, "Comma-formatted live loss failed");
        Assert(f.Database.GetSectorVar(12, "FIGSEC") == "0", "Total live loss did not clear grid");
    }

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
