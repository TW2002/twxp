using MTC;

internal static class GameTimeZoneDetectorTests
{
    public static void Run()
    {
        var detector = new GameTimeZoneDetector();
        var local = new DateTimeOffset(2026, 10, 17, 12, 5, 10, TimeSpan.FromHours(-4));
        detector.Reset(local);
        detector.Observe("Command [TL=01:00:00]:[1] (?=Help)? :", local);
        Equal(string.Empty, detector.Label);
        detector.Observe("-=-=-=-  Current Stats for 01:05:12 PM Sat Oct 17, 2054 -=-=-=-", local);
        Equal("TZ+1H", detector.Label);
        detector.Observe("Commerce report for Risa: 11:05:10 AM Sat Oct 17, 2054", local);
        Equal("TZ+1H", detector.Label);

        detector.Reset(local);
        detector.Observe("Trade Wars 2002 Trader Rankings : 10/17/54 11:05:10 AM", local);
        Equal("TZ-1H", detector.Label);

        detector.Reset(local);
        detector.Observe("Commerce report for Risa: 12:05:10 PM Sat Oct 17, 2054", local);
        Equal(string.Empty, detector.Label);
        detector.Observe("Commerce report for Risa: 01:05:10 PM Sat Oct 17, 2054", local);
        Equal(string.Empty, detector.Label);

        var midnight = new DateTimeOffset(2026, 10, 17, 23, 5, 10, TimeSpan.FromHours(-4));
        detector.Reset(midnight);
        detector.Observe("Current time: 12:05:10 AM", midnight);
        Equal("TZ+1H", detector.Label);

        detector.Reset(local);
        detector.Observe("Commerce report for Risa: 05:35:10 PM Sat Oct 17, 2054", local);
        Equal("TZ+5:30", detector.Label);

        detector.Reset(local);
        detector.Observe("Current time: 01:12:10 PM", local);
        Equal(string.Empty, detector.Label);
        detector.Observe("Commerce report for Risa: 01:21:10 PM Sat Oct 17, 2054", local.AddMinutes(16));
        Equal(string.Empty, detector.Label);
        detector.Observe("Current time: 01:21:10 PM", local.AddMinutes(16));
        Equal("TZ+1H", detector.Label);

        var serverMidnight = new DateTimeOffset(2026, 11, 28, 1, 1, 6, TimeSpan.FromHours(-5));
        const string clockReply = "12:01:05 AM Sat Nov 28, 2054";
        const string computer = "Computer command [TL=00:00:00]:[6781] (?=Help)? ";
        detector.Reset(serverMidnight.AddHours(-1));
        detector.Observe("Commerce report for Risa: 03:01:06 AM Sat Nov 28, 2054", serverMidnight.AddHours(-1));
        Equal("TZ+3H", detector.Label);
        detector.Observe(clockReply, serverMidnight);
        Equal("TZ+3H", detector.Label);
        detector.Observe(computer + "T", serverMidnight);
        detector.Observe(string.Empty, serverMidnight);
        detector.Observe(clockReply, serverMidnight);
        Equal("TZ-1H", detector.Label);

        detector.Observe(computer + "T", serverMidnight);
        detector.Observe("04:01:06 AM Sat Nov 28, 2054", serverMidnight.AddSeconds(6));
        Equal("TZ-1H", detector.Label);
        detector.Observe(computer + "T", serverMidnight.AddSeconds(7));
        detector.Observe(computer + "Q", serverMidnight.AddSeconds(8));
        detector.Observe("04:01:06 AM Sat Nov 28, 2054", serverMidnight.AddSeconds(9));
        Equal("TZ-1H", detector.Label);

        var worldsApart = new DateTimeOffset(2026, 11, 28, 1, 3, 22, TimeSpan.FromHours(-5));
        detector.Reset(worldsApart);
        detector.Observe("Commerce report for: 11:03:22 PM Fri Nov 27, 2054     You can buy:", worldsApart);
        Equal("TZ-2H", detector.Label);
        detector.Reset(worldsApart);
        detector.Observe("Commerce report for: 10:03:22 PM Fri Nov 27, 2054     You can buy:", worldsApart);
        Equal("TZ-3H", detector.Label);

        detector.Reset(local);
        detector.Observe("Current time: 01:12:10 PM", local.AddMinutes(16));
        Equal(string.Empty, detector.Label); // Minutes disagree with the wall clock.

        detector.Reset(local);
        detector.Observe("Current time: 01:05:10 PM", local);
        detector.Clear();
        Equal(string.Empty, detector.Label);
        detector.Observe("Current time: 01:05:10 PM", local);
        Equal(string.Empty, detector.Label);
    }

    private static void Equal(string expected, string actual)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}
