using System.Globalization;
using TWXProxy.Core;

static class BustTimestampTests
{
    public static void StampsAndPersists()
    {
        using var fixture = DatabaseFixture.Create();
        long before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        fixture.Database.SetSectorVar(1234, DatabaseConstants.BustParameterName, "true");
        long after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string value = fixture.Database.GetSectorVar(1234, DatabaseConstants.BustTimeParameterName);
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long timestamp) ||
            timestamp < before || timestamp > after)
            throw new InvalidOperationException($"Expected current UTC Unix seconds, got '{value}'.");

        var recorder = new AutoRecorder();
        recorder.RecordLine("Command [TL=00:00:00]:[2468] (?=Help)? : ");
        recorder.RecordLine("Suddenly you're Busted!");
        if (string.IsNullOrEmpty(fixture.Database.GetSectorVar(2468, DatabaseConstants.BustTimeParameterName)))
            throw new InvalidOperationException("AutoRecorder did not record the shared bust timestamp.");

        fixture.Database.SetSectorVarsBulk([(3000, "BUSTED", "1"), (3001, "BUSTED", "true")]);
        fixture.Database.SaveDatabase();
        using var reopened = new ModDatabase();
        reopened.OpenDatabase(fixture.DatabasePath);
        if (reopened.GetSectorVar(1234, DatabaseConstants.BustTimeParameterName) != value ||
            string.IsNullOrEmpty(reopened.GetSectorVar(3000, DatabaseConstants.BustTimeParameterName)) ||
            string.IsNullOrEmpty(reopened.GetSectorVar(3001, DatabaseConstants.BustTimeParameterName)))
            throw new InvalidOperationException("UTC bust timestamps did not survive database persistence.");
    }

    public static void RepeatedWritesPreserveDates()
    {
        using var fixture = DatabaseFixture.Create();
        string oldDate = DateTime.Now.AddDays(-2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string oldTime = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        fixture.Database.SetSectorVar(100, "BUSTED", "1");
        fixture.Database.SetSectorVar(100, "BUSTDATE", oldDate);
        fixture.Database.SetSectorVar(100, "BUSTTIME", oldTime);
        fixture.Database.SetSectorVar(100, "BUSTED", "true");
        fixture.Database.SetSectorVarsBulk([(100, "BUSTED", "1")]);
        if (fixture.Database.GetSectorVar(100, "BUSTDATE") != oldDate ||
            fixture.Database.GetSectorVar(100, "BUSTTIME") != oldTime)
            throw new InvalidOperationException("A repeated bust flag renewed the original bust.");

        fixture.Database.SetSectorVar(101, "BUSTED", "1");
        fixture.Database.SetSectorVar(101, "BUSTDATE", oldDate);
        fixture.Database.SetSectorVar(101, "BUSTTIME", "");
        fixture.Database.SetSectorVar(101, "BUSTED", "true");
        if (fixture.Database.GetSectorVar(101, "BUSTDATE") != oldDate ||
            !string.IsNullOrEmpty(fixture.Database.GetSectorVar(101, "BUSTTIME")))
            throw new InvalidOperationException("A legacy date-only bust acquired a fabricated timestamp.");

        fixture.Database.SetSectorVar(102, "BUSTED", "1");
        fixture.Database.SetSectorVar(102, "BUSTDATE", "");
        fixture.Database.SetSectorVar(102, "BUSTTIME", "");
        fixture.Database.SetSectorVar(102, "BUSTED", "1");
        if (!string.IsNullOrEmpty(fixture.Database.GetSectorVar(102, "BUSTDATE")) ||
            !string.IsNullOrEmpty(fixture.Database.GetSectorVar(102, "BUSTTIME")))
            throw new InvalidOperationException("A legacy undated bust acquired a fabricated date.");
    }

    public static void ClearingRemovesMetadata()
    {
        using var fixture = DatabaseFixture.Create();
        foreach (string cleared in new[] { "", "0", "false" })
        {
            fixture.Database.SetSectorVar(100, "BUSTED", "1");
            fixture.Database.SetSectorVar(100, "BUSTED", cleared);
            if (!string.IsNullOrEmpty(fixture.Database.GetSectorVar(100, "BUSTDATE")) ||
                !string.IsNullOrEmpty(fixture.Database.GetSectorVar(100, "BUSTTIME")))
                throw new InvalidOperationException($"Clearing with '{cleared}' left bust metadata.");
        }

        fixture.Database.SetSectorVar(101, "BUSTED", "1");
        fixture.Database.SetSectorVar(101, "BUSTDATE", DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (fixture.Database.ClearBustsBefore(DateTime.Now) != 1 ||
            !string.IsNullOrEmpty(fixture.Database.GetSectorVar(101, "BUSTTIME")))
            throw new InvalidOperationException("The existing database clear operation left UTC metadata.");
    }
}
