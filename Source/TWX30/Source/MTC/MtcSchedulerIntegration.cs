using Avalonia.Threading;
using Core = TWXProxy.Core;

namespace MTC;

public partial class MainWindow
{
    private MtcSchedulerWindow? _schedulerWindow;
    private DispatcherTimer? _schedulerTimer;
    private bool _schedulerPolling;
    private readonly HashSet<MtcScheduleTarget> _schedulerBusy = [];
    private readonly Dictionary<(Guid Id, DateTimeOffset Due), (int TabId, DateTimeOffset Since)> _schedulerQuietSince = [];
    private TimeProvider _schedulerClock = TimeProvider.System;

    private void RecordSchedulerGameInput(MtcTabPrototype? tab)
    {
        if (tab != null)
            Interlocked.Exchange(ref tab.LastSchedulerGameInputTicks, _schedulerClock.GetUtcNow().UtcTicks);
    }

    private static bool HasRecentSchedulerGameInput(MtcTabPrototype tab, DateTimeOffset now)
        => Volatile.Read(ref tab.LastSchedulerGameInputTicks) >= (now - MtcScheduleTiming.QuietPeriod).UtcTicks;

    private static MtcScheduleStore ScheduleStore() => new(Path.Combine(AppPaths.ProgramDir, "mtc-schedules.json"));

    private void StartMtcScheduler()
    {
        _schedulerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _schedulerTimer.Tick += (_, _) => _ = PollMtcSchedulesAsync();
        _schedulerTimer.Start();
    }

    private void StopMtcScheduler()
    {
        _schedulerTimer?.Stop();
        _schedulerTimer = null;
    }

    private void OpenMtcScheduler()
    {
        var store = ScheduleStore();
        if (_schedulerWindow is { } existing)
        {
            if (existing.UsesStore(store))
            {
                existing.Activate();
                return;
            }
            existing.Close();
        }

        var window = new MtcSchedulerWindow(store, GetSchedulerTargets, SchedulerScriptDirectory);
        _schedulerWindow = window;
        window.Closed += (_, _) => _schedulerWindow = null;
        ShowOwnedChildWindow(window);
    }

    private (IReadOnlyList<MtcScheduleTarget> Targets, MtcScheduleTarget? Selected) GetSchedulerTargets()
    {
        if (_boundMtcTab is not null)
            CaptureMtcTabSession(_boundMtcTab);
        var targets = _mtcTabs.Select(GetSchedulerTarget).OfType<MtcScheduleTarget>().Distinct()
            .OrderBy(target => target.Game, StringComparer.OrdinalIgnoreCase).ToArray();
        return (targets, ActiveMtcTab is { } active ? GetSchedulerTarget(active) : null);
    }

    private static MtcScheduleTarget? GetSchedulerTarget(MtcTabPrototype tab)
    {
        if (!tab.IsLiveSession || Volatile.Read(ref tab.Closed) != 0)
            return null;
        string game = GetConfiguredGameName(tab.EmbeddedGameName, tab.EmbeddedGameConfig, tab.State);
        string host = tab.State.Host.Trim().ToLowerInvariant();
        return string.IsNullOrWhiteSpace(game) || string.IsNullOrEmpty(host) ? null
            : new MtcScheduleTarget(NormalizeGameName(game).ToLowerInvariant(), host, tab.State.Port,
                tab.State.GameLetter.Trim().ToUpperInvariant());
    }

    private string SchedulerScriptDirectory() => !string.IsNullOrWhiteSpace(_appPrefs.ScriptsDirectory)
        ? _appPrefs.ScriptsDirectory : Path.Combine(AppPaths.ProgramDir, "scripts");

    private MtcTabPrototype? FindScheduledTab(MtcScheduleTarget target)
    {
        var matches = _mtcTabs.Where(tab => GetSchedulerTarget(tab) == target && IsMtcTabConnectedToServer(tab))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool CanDispatchScheduledJob(MtcTabPrototype tab, MtcScheduleKind kind)
        => kind == MtcScheduleKind.Script ? GetScheduledInterpreter(tab) != null :
            tab.Mombot.Enabled && tab.Mombot.IsAttached && tab.Mombot.Config.AcceptSelfCommands;

    private static bool HasUnverifiedRemoteScripts(MtcTabPrototype tab)
        => !tab.State.EmbeddedProxy && (!string.IsNullOrEmpty(tab.State.RemoteProxyServerId) ||
            !string.IsNullOrEmpty(tab.State.RemoteProxyGameId));

    private static Core.ModInterpreter? GetScheduledInterpreter(MtcTabPrototype tab) =>
        tab.RuntimeContext.ActiveInterpreter ?? tab.RuntimeContext.TWXInterpreter as Core.ModInterpreter;

    private static bool HasScheduledGameWork(MtcTabPrototype tab, bool checkDispatchQueue = true)
    {
        if ((checkDispatchQueue && !tab.MombotLocalDispatchTail.IsCompleted) || tab.Mombot.CommandInProgress ||
            tab.MombotStartupDataGatherRunning || tab.MombotStartupFinalizeRunning || tab.PythonScripts.HasRunningScripts)
            return true;

        return Core.ProxyGameOperations.GetRunningScripts(GetScheduledInterpreter(tab))
            .Any(script => !script.IsBot && !IsSchedulerBotOrWatcher(script.Reference));
    }

    private static bool IsSchedulerBotOrWatcher(string reference)
    {
        string name = Path.GetFileName(reference.Replace('\\', '/'));
        return name.Equals("mombot.cts", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("mombot.ts", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("watcher.cts", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("watcher.ts", StringComparison.OrdinalIgnoreCase);
    }

    private async Task PollMtcSchedulesAsync()
    {
        if (_schedulerTimer == null || _mainWindowClosing || _schedulerPolling)
            return;
        _schedulerPolling = true;
        var store = ScheduleStore();
        try
        {
            var rows = await store.ReadAsync();
            if (_schedulerTimer == null || _mainWindowClosing)
                return;
            if (_schedulerWindow is { } window && window.UsesStore(store))
                window.ShowRows(rows);
            var now = _schedulerClock.GetUtcNow();
            var due = rows.Where(job => job.NextRunUtc is { } next && next <= now).ToArray();
            if (_schedulerQuietSince.Count != 0)
            {
                var pending = due.Select(job => (job.Id, job.NextRunUtc!.Value)).ToHashSet();
                foreach (var key in _schedulerQuietSince.Keys.Where(key => !pending.Contains(key)).ToArray())
                    _schedulerQuietSince.Remove(key);
            }
            if (due.Length == 0)
                return;

            if (_boundMtcTab is not null)
                CaptureMtcTabSession(_boundMtcTab);
            var decisions = new Dictionary<(Guid Id, DateTimeOffset Due), MtcScheduleDecision>();
            foreach (var group in due.GroupBy(job => job.Target))
            {
                var tab = FindScheduledTab(group.Key);
                bool busy = tab != null && (_schedulerBusy.Contains(group.Key) || HasScheduledGameWork(tab));
                foreach (var job in group)
                {
                    if (DecideScheduledRun(job, tab, busy, now) is { } decision)
                        decisions[(job.Id, job.NextRunUtc!.Value)] = decision;
                }
            }
            if (decisions.Count == 0)
                return;
            var runs = await store.ClaimAsync(now, TimeZoneInfo.Local, decisions);
            foreach (var run in runs)
            {
                foreach (var job in due.Where(job => job.Target == run.Target))
                    _schedulerQuietSince.Remove((job.Id, job.NextRunUtc!.Value));
                _schedulerBusy.Add(run.Target);
                _ = FinishMtcScheduledRunAsync(store, run);
            }
        }
        catch (Exception ex)
        {
            _schedulerWindow?.ShowError(ex.Message);
        }
        finally { _schedulerPolling = false; }
    }

    private MtcScheduleDecision? DecideScheduledRun(MtcScheduledJob job, MtcTabPrototype? tab, bool busy, DateTimeOffset now)
    {
        var key = (job.Id, Due: job.NextRunUtc!.Value);
        var age = now - key.Due;
        if (age >= (job.WaitingForIdle ? MtcScheduleTiming.MaxIdleWait : MtcScheduleTiming.DispatchGrace))
            return MtcScheduleDecision.Missed;
        if (tab == null)
        {
            _schedulerQuietSince.Remove(key);
            return null;
        }
        if (HasUnverifiedRemoteScripts(tab))
            return MtcScheduleDecision.SkipUnverified;
        bool inQuietWindow = _schedulerQuietSince.TryGetValue(key, out var quiet) && quiet.TabId == tab.Id;
        if (inQuietWindow && Volatile.Read(ref tab.LastSchedulerGameInputTicks) >= quiet.Since.UtcTicks)
            return MtcScheduleDecision.SkipForInput;
        if (busy)
        {
            _schedulerQuietSince.Remove(key);
            return job.WaitingForIdle ? null : MtcScheduleDecision.WaitForIdle;
        }

        if (job.WaitingForIdle)
        {
            if (!inQuietWindow)
            {
                quiet = (tab.Id, now);
                _schedulerQuietSince[key] = quiet;
                if (HasRecentSchedulerGameInput(tab, now))
                    return MtcScheduleDecision.SkipForInput;
            }
            if (now - quiet.Since < MtcScheduleTiming.QuietPeriod)
                return null;
        }
        else if (HasRecentSchedulerGameInput(tab, now))
            return MtcScheduleDecision.SkipForInput;

        return CanDispatchScheduledJob(tab, job.Kind) ? MtcScheduleDecision.Dispatch : null;
    }

    private async Task FinishMtcScheduledRunAsync(MtcScheduleStore store, MtcScheduledJob job)
    {
        try
        {
            string result;
            try { result = await DispatchScheduledJobAsync(job); }
            catch (Exception ex) { result = $"Failed: {ex.Message}"; }
            await store.RecordResultAsync(job, result);
        }
        catch (Exception ex)
        {
            _schedulerWindow?.ShowError(ex.Message);
            Core.GlobalModules.DebugLog($"[MTC Scheduler] Could not record result: {ex.Message}\n");
        }
        finally { _schedulerBusy.Remove(job.Target); }
    }

    private async Task<string> DispatchScheduledJobAsync(MtcScheduledJob job)
    {
        if (_schedulerTimer == null || _mainWindowClosing)
            return "Missed: MTC is closing";
        if (_boundMtcTab is not null)
            CaptureMtcTabSession(_boundMtcTab);
        if (FindScheduledTab(job.Target) is not { } tab || !CanDispatchScheduledJob(tab, job.Kind))
            return "Missed: target session is no longer ready";

        var interpreter = GetScheduledInterpreter(tab);
        var connection = tab.GameInstance;
        long inputBeforeDispatch = Volatile.Read(ref tab.LastSchedulerGameInputTicks);
        string? CheckDispatch(bool checkQueue = true)
        {
            var now = _schedulerClock.GetUtcNow();
            if (_mainWindowClosing || GetSchedulerTarget(tab) != job.Target ||
                !ReferenceEquals(connection, tab.GameInstance) || !ReferenceEquals(interpreter, GetScheduledInterpreter(tab)) ||
                !IsMtcTabConnectedToServer(tab) || !CanDispatchScheduledJob(tab, job.Kind))
                return "Missed: target session is no longer ready";
            if (HasUnverifiedRemoteScripts(tab))
                return MtcScheduleTiming.SkippedUnverified;
            if (HasRecentSchedulerGameInput(tab, now) || Volatile.Read(ref tab.LastSchedulerGameInputTicks) != inputBeforeDispatch)
                return MtcScheduleTiming.SkippedForInput;
            if (HasScheduledGameWork(tab, checkQueue))
                return MtcScheduleTiming.BecameBusy;
            return null;
        }

        if (CheckDispatch() is { } blocked)
            return blocked;
        if (!MtcScheduleTiming.ValidArguments(job.Kind, job.Arguments))
            return "Failed: invalid arguments";
        if (job.Kind == MtcScheduleKind.Mombot)
        {
            if (!MtcScheduleTiming.IsMombotCommand(job.Command))
                return "Failed: invalid Mombot command";
            string? blockedAtDispatch = null;
            var results = await ExecuteInOptionalMtcTabSessionAsync(tab, () =>
            {
                blockedAtDispatch = CheckDispatch();
                return blockedAtDispatch != null
                    ? Task.FromResult<IReadOnlyList<mombot.mombotDispatchResult>>([])
                    : DispatchMombotLocalInputWithResultsAsync(job.CommandLine,
                        () => (blockedAtDispatch = CheckDispatch(checkQueue: false)) == null);
            });
            if (blockedAtDispatch != null)
                return blockedAtDispatch;
            if (results.Count == 0)
                return "Missed: Mombot command was not dispatched";
            var failed = results.FirstOrDefault(result => !result.Success);
            return failed is null ? "Command dispatched" : $"Failed: {failed.Message}";
        }

        if (interpreter == null || !MtcScheduleTiming.IsTwxScriptPath(job.Command) || !File.Exists(job.Command))
            return "Failed: TWX script is no longer available";
        bool started = false;
        string? blockedOnWorker = null;
        await Task.Run(() => ExecuteInMtcTabBackgroundContext(tab, () =>
        {
            if ((blockedOnWorker = CheckDispatch()) != null)
                return;
            interpreter.Load(job.Command, false, script =>
            {
                MtcScheduleTiming.ApplyTwxArguments(script, job.Arguments);
                started = true;
            });
        }));
        return blockedOnWorker ?? (started ? "Script dispatched" : "Failed: script did not start");
    }
}
