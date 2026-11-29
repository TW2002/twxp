using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TWXProxy.Core;

namespace MTC;

internal enum MtcScheduleKind { Mombot, Script }
internal enum MtcScheduleDecision { WaitForIdle, Dispatch, SkipForInput, SkipUnverified, Missed }

internal sealed record MtcScheduleTarget(string Game, string Host, int Port, string Letter)
{
    public override string ToString() => $"{Game}  ({Host}:{Port}{(Letter.Length == 0 ? "" : $" / {Letter}")})";
}

internal sealed record MtcScheduledJob(Guid Id, MtcScheduleTarget Target, MtcScheduleKind Kind,
    string Command, string Arguments, bool Daily, DateOnly Date, TimeOnly Time, DateTimeOffset? NextRunUtc,
    DateTimeOffset? LastScheduledUtc = null, string LastResult = "", bool WaitingForIdle = false)
{
    [JsonIgnore] public string CommandLine => Arguments.Length == 0 ? Command : $"{Command} {Arguments}";
}

internal static class MtcScheduleTiming
{
    internal static readonly TimeSpan DispatchGrace = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan MaxIdleWait = TimeSpan.FromDays(1);
    internal const string SkippedForInput = "Skipped: interactive game input";
    internal const string SkippedUnverified = "Skipped: remote script activity could not be verified";
    internal const string BecameBusy = "Waiting: the game became busy before dispatch";

    internal static DateTimeOffset Occurrence(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        DateTime local = date.ToDateTime(time);
        // A missing DST time runs at the first valid minute; a repeated time runs once.
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(1);
        if (zone.IsAmbiguousTime(local))
            return new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).ToUniversalTime();
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
    }

    internal static DateTimeOffset NextDaily(DateTimeOffset after, TimeOnly time, TimeZoneInfo zone)
    {
        DateOnly date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        DateTimeOffset today = Occurrence(date, time, zone);
        return today > after ? today : Occurrence(date.AddDays(1), time, zone);
    }

    internal static bool IsTwxScriptPath(string path) => Path.IsPathFullyQualified(path) &&
        (string.Equals(Path.GetExtension(path), ".ts", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Path.GetExtension(path), ".cts", StringComparison.OrdinalIgnoreCase));

    internal static bool IsMombotCommand(string command) => command.Length != 0 &&
        command.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '?');

    internal static bool ValidArguments(MtcScheduleKind kind, string arguments)
        => !arguments.Any(ch => char.IsControl(ch) || (kind == MtcScheduleKind.Mombot && ch == '|'));

    internal static void ApplyTwxArguments(Script script, string arguments)
    {
        script.SetScriptVarIgnoreCase("$ARGS", arguments);
        string[] words = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        script.SetScriptVarIgnoreCase("$ARGC", words.Length.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < words.Length; i++)
            script.SetScriptVarIgnoreCase($"$ARG{i + 1}", words[i]);
    }
}

internal sealed class MtcScheduleStore(string path)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal string FilePath => path;

    internal Task<List<MtcScheduledJob>> ReadAsync() => Task.Run(Read);

    internal Task AddAsync(MtcScheduledJob job) => MutateAsync(rows =>
    {
        rows.Add(job);
        return (true, true);
    });

    internal Task RemoveAsync(Guid id) => MutateAsync(rows => (rows.RemoveAll(job => job.Id == id) > 0, true));

    internal Task<IReadOnlyList<MtcScheduledJob>> ClaimAsync(DateTimeOffset now, TimeZoneInfo zone,
        IReadOnlyDictionary<(Guid Id, DateTimeOffset Due), MtcScheduleDecision> decisions)
        => MutateAsync<IReadOnlyList<MtcScheduledJob>>(rows =>
        {
            List<MtcScheduledJob> runs = [];
            bool changed = false;
            var claimedTargets = new HashSet<MtcScheduleTarget>();
            foreach (var (job, index) in rows.Select((job, index) => (job, index)).OrderBy(item => item.job.NextRunUtc).ToArray())
            {
                if (job.NextRunUtc is not { } due || due > now ||
                    !decisions.TryGetValue((job.Id, due), out var decision))
                    continue;
                if (decision == MtcScheduleDecision.Missed && job.WaitingForIdle && now - due < MtcScheduleTiming.MaxIdleWait)
                    continue;
                if (decision == MtcScheduleDecision.WaitForIdle ||
                    (decision == MtcScheduleDecision.Dispatch && !claimedTargets.Add(job.Target)))
                {
                    if (!job.WaitingForIdle)
                    {
                        rows[index] = job with { WaitingForIdle = true };
                        changed = true;
                    }
                    continue;
                }

                rows[index] = job with
                {
                    NextRunUtc = job.Daily ? MtcScheduleTiming.NextDaily(now, job.Time, zone) : null,
                    LastScheduledUtc = due,
                    LastResult = decision switch
                    {
                        MtcScheduleDecision.Dispatch => "Dispatching",
                        MtcScheduleDecision.SkipForInput => MtcScheduleTiming.SkippedForInput,
                        MtcScheduleDecision.SkipUnverified => MtcScheduleTiming.SkippedUnverified,
                        _ => "Missed",
                    },
                    WaitingForIdle = false,
                };
                changed = true;
                if (decision == MtcScheduleDecision.Dispatch)
                    runs.Add(job);
            }
            return (changed, runs);
        });

    internal Task RecordResultAsync(MtcScheduledJob run, string result) => MutateAsync(rows =>
    {
        int index = rows.FindIndex(job => job.Id == run.Id && job.LastScheduledUtc == run.NextRunUtc);
        if (index < 0)
            return (false, true);
        if (result == MtcScheduleTiming.BecameBusy && rows[index].LastResult == "Dispatching")
            rows[index] = run with { WaitingForIdle = true };
        else
            rows[index] = rows[index] with { LastResult = result };
        return (true, true);
    });

    private List<MtcScheduledJob> Read()
    {
        try { return JsonSerializer.Deserialize<List<MtcScheduledJob>>(File.ReadAllText(path), Json) ?? []; }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }

    private Task<T> MutateAsync<T>(Func<List<MtcScheduledJob>, (bool Changed, T Value)> mutation) => Task.Run(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Multiple MTC processes share the schedule file. Claim before dispatch so a run cannot be replayed.
        using var gate = AcquireLock();
        var rows = Read();
        var (changed, value) = mutation(rows);
        if (changed)
            SafeJsonFile.WriteAllTextAtomic(path, JsonSerializer.Serialize(rows, Json));
        return value;
    });

    private FileStream AcquireLock()
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 12) { Thread.Sleep(25); }
        }
    }
}
