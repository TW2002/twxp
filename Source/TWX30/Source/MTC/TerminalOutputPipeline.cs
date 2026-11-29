using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Avalonia;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using SkiaSharp;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Core = TWXProxy.Core;

namespace MTC;

public partial class MainWindow
{
    private static readonly TimeSpan TerminalActiveDisplayDrainDelay = TimeSpan.Zero;
    private static readonly TimeSpan TerminalCatchUpDisplayDrainDelay = TimeSpan.Zero;
    private static readonly TimeSpan TerminalActiveDisplayDrainMinInterval = TimeSpan.FromMilliseconds(8);
    private static readonly TimeSpan TerminalCatchUpDisplayDrainMinInterval = TimeSpan.FromMilliseconds(4);
    private static readonly TimeSpan TerminalInactiveDisplayDrainMinInterval = TimeSpan.FromMilliseconds(12);
    private static readonly TimeSpan SessionLogDrainDelay = TimeSpan.FromMilliseconds(150);
    private const int ActiveDisplayDrainChunkLimit = 2048;
    private const int ActiveDisplayDrainByteLimit = 2 * 1024 * 1024;
    private const double ActiveDisplayDrainMilliseconds = 14;
    private const int CatchUpDisplayDrainThreshold = 512;
    private const long CatchUpDisplayDrainByteThreshold = 256 * 1024;
    private const int CatchUpDisplayDrainChunkLimit = 4096;
    private const int CatchUpDisplayDrainByteLimit = 4 * 1024 * 1024;
    private const double CatchUpDisplayDrainMilliseconds = 8;
    private const double InactiveDisplayDrainMilliseconds = 4;
    private const int InactiveVisualSnapshotMaxBytes = 512 * 1024;

    private MtcTabPrototype? ResolveTerminalOwner(MtcTabPrototype? owner)
    {
        if (owner is not null)
            return owner;
        return ResolveCurrentMtcTabContext();
    }

    private void SetTerminalLivePaused(bool paused)
    {
        var owner = ResolveCurrentMtcTabContext();
        _terminalLivePaused = paused;
        if (owner is not null)
        {
            lock (owner.DisplayIngressSync)
            {
                if (paused)
                    ClearPendingTerminalDisplayBacklog(owner);
                else
                    owner.Parser.ResetState();
                owner.TerminalLivePaused = paused;
            }
        }
        UpdateTerminalLiveSelector();
    }

    private bool IsEmbeddedTerminalClientDeaf()
        => IsEmbeddedTerminalClientDeaf(ResolveCurrentMtcTabContext());

    private bool IsEmbeddedTerminalClientDeaf(MtcTabPrototype? owner)
    {
        return (owner?.GameInstance ?? _gameInstance)?.GetClientType(EmbeddedLocalClientIndex) == Core.ClientType.Deaf;
    }

    private bool HasPendingSessionLogBacklog()
        => HasPendingSessionLogBacklog(ResolveCurrentMtcTabContext());

    private bool HasPendingSessionLogBacklog(MtcTabPrototype? owner)
    {
        if (!(owner?.PendingSessionLogChunks ?? _pendingSessionLogChunks).IsEmpty)
            return true;

        return owner is not null
            ? Interlocked.CompareExchange(ref owner.SessionLogDrainScheduled, 0, 0) != 0
            : Interlocked.CompareExchange(ref _sessionLogDrainScheduled, 0, 0) != 0;
    }

    private void SyncEmbeddedTerminalClientType(Core.ClientType clientType)
    {
        SyncEmbeddedTerminalClientTypeStateOnly(ResolveCurrentMtcTabContext(), clientType);
        if (clientType != Core.ClientType.Deaf)
            FlushDeferredPanelRefreshes();
    }

    private void SyncEmbeddedTerminalClientTypeStateOnly(MtcTabPrototype? owner, Core.ClientType clientType)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        // Explicit script DEAF still has its legacy behavior. It does not change
        // the display-only pause or discard already queued display output.
        ClearPausedTerminalChunks(owner);
        if (clientType == Core.ClientType.Deaf)
            ClearPendingSessionLogChunks(owner);
    }

    // Caller holds DisplayIngressSync.
    private static void ClearPendingTerminalDisplayBacklog(MtcTabPrototype owner)
    {
        while (owner.PendingDisplayChunks.TryDequeue(out _)) { }
        owner.InactiveDisplaySnapshotStart = 0;
        owner.InactiveDisplaySnapshotLength = 0;
        Interlocked.Exchange(ref owner.PendingDisplayChunkCount, 0);
        Interlocked.Exchange(ref owner.PendingDisplayByteCount, 0);
    }

    private void EnqueueDisplayChunk(byte[] chunk, bool force = false)
        => EnqueueDisplayChunk(ResolveCurrentMtcTabContext(), chunk, force);

    private void EnqueueDisplayChunk(MtcTabPrototype? owner, byte[] chunk, bool force = false)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        if (chunk.Length == 0)
            return;

        RecordMtcPerf(owner, "display.enqueue.chunks");
        RecordMtcPerf(owner, "display.enqueue.bytes", chunk.Length);

        lock (owner.DisplayIngressSync)
        {
            // Record at ingress so pausing or trimming display output does not
            // change the on-disk terminal recording.
            owner.Parser.RawBytesObserved?.Invoke(chunk, 0, chunk.Length);
            if (MtcPerfSwitches.DisableTerminalRendering)
            {
                RecordMtcSubsystemSkipped(owner, "terminal-render");
                return;
            }
            if (owner.TerminalLivePaused && !force)
            {
                RecordMtcPerf(owner, "display.enqueue.paused_skipped");
                return;
            }
            if (_appPrefs.ConserveMemory && !ShouldRenderMtcTabTerminal(owner))
            {
                RetainInactiveDisplaySnapshot(owner, chunk);
                return;
            }

            PromoteInactiveDisplaySnapshot(owner);
            QueueDisplayChunk(owner, chunk);
        }

        ScheduleDisplayDrain(owner, TerminalActiveDisplayDrainDelay);
    }

    private static void QueueDisplayChunk(MtcTabPrototype owner, byte[] chunk)
    {
        Interlocked.Increment(ref owner.PendingDisplayChunkCount);
        Interlocked.Add(ref owner.PendingDisplayByteCount, chunk.Length);
        owner.PendingDisplayChunks.Enqueue(new PendingDisplayChunk(chunk));
    }

    // Callers hold DisplayIngressSync so that a visibility change cannot reorder new bytes.
    private void RetainInactiveDisplaySnapshot(MtcTabPrototype owner, byte[] chunk)
    {
        byte[] ring = owner.InactiveDisplaySnapshotBuffer;
        if (ring.Length != InactiveVisualSnapshotMaxBytes)
            ring = owner.InactiveDisplaySnapshotBuffer = new byte[InactiveVisualSnapshotMaxBytes];

        int copyLength = Math.Min(chunk.Length, ring.Length);
        int sourceOffset = chunk.Length - copyLength;
        if (chunk.Length > ring.Length)
        {
            owner.InactiveDisplaySnapshotStart = 0;
            owner.InactiveDisplaySnapshotLength = 0;
        }
        int dropped = Math.Max(0, owner.InactiveDisplaySnapshotLength + copyLength - ring.Length);
        owner.InactiveDisplaySnapshotStart = (owner.InactiveDisplaySnapshotStart + dropped) % ring.Length;
        owner.InactiveDisplaySnapshotLength -= dropped;
        int writeOffset = (owner.InactiveDisplaySnapshotStart + owner.InactiveDisplaySnapshotLength) % ring.Length;
        int first = Math.Min(copyLength, ring.Length - writeOffset);
        Buffer.BlockCopy(chunk, sourceOffset, ring, writeOffset, first);
        if (first < copyLength)
            Buffer.BlockCopy(chunk, sourceOffset + first, ring, 0, copyLength - first);
        owner.InactiveDisplaySnapshotLength += copyLength;
        RecordMtcPerf(owner, "display.inactive.snapshot.bytes", chunk.Length);
        if (dropped > 0 || sourceOffset > 0)
            RecordMtcPerf(owner, "display.inactive.snapshot.trim_bytes", dropped + sourceOffset);
    }

    // Callers hold DisplayIngressSync; queued chunks always precede the snapshot.
    private static void PromoteInactiveDisplaySnapshot(MtcTabPrototype owner)
    {
        int length = owner.InactiveDisplaySnapshotLength;
        if (length == 0)
            return;

        byte[] ring = owner.InactiveDisplaySnapshotBuffer;
        var snapshot = new byte[length];
        int first = Math.Min(length, ring.Length - owner.InactiveDisplaySnapshotStart);
        Buffer.BlockCopy(ring, owner.InactiveDisplaySnapshotStart, snapshot, 0, first);
        if (first < length)
            Buffer.BlockCopy(ring, 0, snapshot, first, length - first);
        owner.InactiveDisplaySnapshotStart = 0;
        owner.InactiveDisplaySnapshotLength = 0;
        QueueDisplayChunk(owner, snapshot);
    }

    private bool SetDeckConsoleVisibility(MtcTabPrototype owner, bool visible)
    {
        bool wasVisible;
        lock (owner.DisplayIngressSync)
        {
            wasVisible = Volatile.Read(ref owner.DeckConsoleVisible) != 0;
            if (visible && !wasVisible)
                PromoteInactiveDisplaySnapshot(owner);
            Interlocked.Exchange(ref owner.DeckConsoleVisible, visible ? 1 : 0);
        }
        if (visible && !wasVisible)
            SchedulePendingDisplayOnActivation(owner);
        return wasVisible;
    }

    private void ApplyConserveMemoryPreference()
    {
        foreach (MtcTabPrototype tab in _mtcTabs)
        {
            lock (tab.DisplayIngressSync)
            {
                if (!_appPrefs.ConserveMemory)
                {
                    PromoteInactiveDisplaySnapshot(tab);
                    tab.InactiveDisplaySnapshotBuffer = Array.Empty<byte>();
                }
            }

            if (!tab.PendingDisplayChunks.IsEmpty)
                ScheduleDisplayDrain(tab, TimeSpan.Zero);
        }
    }

    private void ScheduleDisplayDrain(TimeSpan delay)
        => ScheduleDisplayDrain(ResolveCurrentMtcTabContext(), delay);

    private void ScheduleDisplayDrain(MtcTabPrototype? owner, TimeSpan delay)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;
        MtcTabPrototype drainOwner = owner;

        if (Interlocked.Exchange(ref drainOwner.DisplayDrainScheduled, 1) != 0)
            return;

        TimeSpan effectiveDelay = delay <= TimeSpan.Zero
            ? GetDisplayDrainThrottleDelay(drainOwner)
            : delay;

        bool catchUp = IsDisplayDrainCatchUp(drainOwner);
        DispatcherPriority priority = !ShouldRenderMtcTabTerminal(drainOwner) || catchUp
            ? DispatcherPriority.Background
            : DispatcherPriority.Render;

        if (effectiveDelay <= TimeSpan.Zero)
        {
            long postedTicks = RecordMtcUiPostStart(drainOwner, "display.drain", priority);
            Dispatcher.UIThread.Post(() => RunScheduledDisplayDrain(drainOwner, "display.drain", postedTicks), priority);
            return;
        }

        DispatcherTimer timer = drainOwner.DisplayDrainTimer ??= new DispatcherTimer(DispatcherPriority.Background);
        if (!drainOwner.DisplayDrainTimerWired)
        {
            timer.Tick += (_, _) =>
            {
                drainOwner.DisplayDrainTimer?.Stop();
                RunScheduledDisplayDrain(drainOwner, "display.drain.delayed");
            };
            drainOwner.DisplayDrainTimerWired = true;
        }

        RecordMtcUiPost(drainOwner, "display.drain.delayed", DispatcherPriority.Background);
        timer.Stop();
        timer.Interval = effectiveDelay;
        timer.Start();
    }

    private TimeSpan GetDisplayDrainThrottleDelay(MtcTabPrototype owner)
    {
        long lastTicks = Volatile.Read(ref owner.LastDisplayDrainTicks);
        if (lastTicks <= 0)
            return TimeSpan.Zero;

        TimeSpan elapsed = Stopwatch.GetElapsedTime(lastTicks);
        TimeSpan minInterval = !ShouldRenderMtcTabTerminal(owner)
            ? TerminalInactiveDisplayDrainMinInterval
            : IsDisplayDrainCatchUp(owner)
            ? TerminalCatchUpDisplayDrainMinInterval
            : TerminalActiveDisplayDrainMinInterval;

        return elapsed >= minInterval ? TimeSpan.Zero : minInterval - elapsed;
    }

    private void RunScheduledDisplayDrain(MtcTabPrototype owner, string source)
        => RunScheduledDisplayDrain(owner, source, 0);

    private void RunScheduledDisplayDrain(MtcTabPrototype owner, string source, long postedTicks)
    {
        RecordMtcUiRun(owner, source, postedTicks);
        ExecuteInMtcTabBackgroundContext(owner, () => DrainPendingDisplayChunks(owner));
    }

    private bool HasPendingTerminalDisplayBacklog()
        => HasPendingTerminalDisplayBacklog(ResolveCurrentMtcTabContext());

    private bool HasPendingTerminalDisplayBacklog(MtcTabPrototype? owner)
    {
        if (!(owner?.PendingDisplayChunks ?? _pendingDisplayChunks).IsEmpty)
            return true;

        if (owner is not null && Volatile.Read(ref owner.InactiveDisplaySnapshotLength) > 0)
            return true;

        return owner is not null
            ? Interlocked.CompareExchange(ref owner.DisplayDrainScheduled, 0, 0) != 0
            : Interlocked.CompareExchange(ref _displayDrainScheduled, 0, 0) != 0;
    }

    private void DrainPendingDisplayChunks()
        => DrainPendingDisplayChunks(ResolveCurrentMtcTabContext());

    private void DrainPendingDisplayChunks(MtcTabPrototype? owner)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        var ownerTab = owner;

        if (!IsMtcTabBackgroundContext(ownerTab))
        {
            RecordMtcPerf(ownerTab, "display.drain.background_context_handoff");
            ExecuteInMtcTabBackgroundContext(ownerTab, () => DrainPendingDisplayChunks(ownerTab));
            return;
        }

        long started = Stopwatch.GetTimestamp();
        int queuedAtStart = Volatile.Read(ref ownerTab.PendingDisplayChunkCount);
        RecordMtcPerf(ownerTab, "display.drain.start");
        RecordMtcPerf(ownerTab, "display.drain.queued_start", queuedAtStart);
        bool catchUp = IsDisplayDrainCatchUp(ownerTab);
        bool inactive = !ShouldRenderMtcTabTerminal(ownerTab);
        if (catchUp)
            RecordMtcPerf(ownerTab, "display.drain.catchup");

        int processed = DrainDisplayQueueToBuffer(
            ownerTab,
            inactive || catchUp ? CatchUpDisplayDrainChunkLimit : ActiveDisplayDrainChunkLimit,
            inactive || catchUp ? CatchUpDisplayDrainByteLimit : ActiveDisplayDrainByteLimit,
            inactive ? InactiveDisplayDrainMilliseconds : catchUp ? CatchUpDisplayDrainMilliseconds : ActiveDisplayDrainMilliseconds);
        RecordMtcPerf(ownerTab, "display.drain.processed", processed);
        RecordMtcPerfDuration(ownerTab, "display.drain", started);
        Volatile.Write(ref ownerTab.LastDisplayDrainTicks, Stopwatch.GetTimestamp());

        Interlocked.Exchange(ref ownerTab.DisplayDrainScheduled, 0);

        if (!ownerTab.PendingDisplayChunks.IsEmpty)
        {
            var nextDelay = IsDisplayDrainCatchUp(ownerTab)
                ? TerminalCatchUpDisplayDrainDelay
                : TerminalActiveDisplayDrainDelay;
            ScheduleDisplayDrain(ownerTab, nextDelay);
            return;
        }

        FlushDeferredPanelRefreshes();
    }

    private static bool IsDisplayDrainCatchUp(MtcTabPrototype owner) =>
        Volatile.Read(ref owner.PendingDisplayChunkCount) >= CatchUpDisplayDrainThreshold ||
        Volatile.Read(ref owner.PendingDisplayByteCount) >= CatchUpDisplayDrainByteThreshold;

    private void SchedulePendingDisplayOnActivation(MtcTabPrototype owner)
    {
        if (!owner.PendingDisplayChunks.IsEmpty)
            ScheduleDisplayDrain(owner, TimeSpan.Zero);
    }

    private int DrainDisplayQueueToBuffer(
        MtcTabPrototype ownerTab,
        int maxChunksPerPass,
        int maxBytesPerPass,
        double maxMillisecondsPerPass)
    {
        int processedChunks = 0;
        int processedBytes = 0;
        long startedAt = Stopwatch.GetTimestamp();
        var displayQueue = ownerTab.PendingDisplayChunks;
        var targetBuffer = ownerTab.Buffer;
        var targetParser = ownerTab.Parser;

        using (targetBuffer.BeginUpdate())
        {
            while (displayQueue.TryDequeue(out PendingDisplayChunk chunk))
            {
                DecrementPendingDisplayBacklog(ownerTab, chunk.Bytes.Length);

                if (chunk.Bytes.Length > 0)
                {
                    targetParser.FeedVisualSnapshot(chunk.Bytes, chunk.Bytes.Length);
                    processedBytes += chunk.Bytes.Length;
                    RecordMtcPerf(ownerTab, "display.feed.bytes", chunk.Bytes.Length);
                }

                processedChunks++;

                if (!displayQueue.IsEmpty &&
                    (processedChunks >= maxChunksPerPass ||
                     processedBytes >= maxBytesPerPass ||
                     (maxMillisecondsPerPass > 0 &&
                      Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds >= maxMillisecondsPerPass)))
                {
                    break;
                }
            }
        }

        RecordMtcPerf(ownerTab, "display.feed.chunks", processedChunks);
        RecordMtcPerf(ownerTab, "display.feed.total_bytes", processedBytes);
        RecordMtcPerfDuration(ownerTab, "display.feed", startedAt);
        return processedChunks;
    }

    private static void DecrementPendingDisplayBacklog(MtcTabPrototype ownerTab, int byteCount)
    {
        DecrementPendingDisplayChunkCount(ownerTab);
        if (byteCount <= 0)
            return;

        while (true)
        {
            long current = Volatile.Read(ref ownerTab.PendingDisplayByteCount);
            if (current <= 0)
                return;

            long next = Math.Max(0, current - byteCount);
            if (Interlocked.CompareExchange(ref ownerTab.PendingDisplayByteCount, next, current) == current)
                return;
        }
    }

    private static void DecrementPendingDisplayChunkCount(MtcTabPrototype ownerTab)
    {
        while (true)
        {
            int current = Volatile.Read(ref ownerTab.PendingDisplayChunkCount);
            if (current <= 0)
                return;

            if (Interlocked.CompareExchange(ref ownerTab.PendingDisplayChunkCount, current - 1, current) == current)
                return;
        }
    }

    private void QueueSessionLogChunk(byte[] chunk)
        => QueueSessionLogChunk(ResolveCurrentMtcTabContext(), chunk);

    private void QueueSessionLogChunk(MtcTabPrototype? owner, byte[] chunk)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        if (chunk.Length == 0)
            return;

        RecordMtcPerf(owner, "sessionlog.enqueue.chunks");
        RecordMtcPerf(owner, "sessionlog.enqueue.bytes", chunk.Length);
        if (owner is not null)
        {
            Interlocked.Increment(ref owner.PendingSessionLogChunkCount);
            Interlocked.Add(ref owner.PendingSessionLogByteCount, chunk.Length);
            owner.PendingSessionLogChunks.Enqueue(chunk);
            if (Interlocked.Exchange(ref owner.SessionLogDrainScheduled, 1) != 0)
                return;
        }
        else
        {
            _pendingSessionLogChunks.Enqueue(chunk);
            if (Interlocked.Exchange(ref _sessionLogDrainScheduled, 1) != 0)
                return;
        }

        ScheduleSessionLogDrain(owner);
    }

    private void DrainSessionLogChunks()
        => DrainSessionLogChunks(ResolveCurrentMtcTabContext());

    private void DrainSessionLogChunks(MtcTabPrototype? owner)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        if (!IsMtcTabBackgroundContext(owner))
        {
            RecordMtcPerf(owner, "sessionlog.drain.background_context_handoff");
            ExecuteInMtcTabBackgroundContext(owner, () => DrainSessionLogChunks(owner));
            return;
        }

        var logQueue = owner?.PendingSessionLogChunks ?? _pendingSessionLogChunks;
        var targetLog = owner?.SessionLog ?? _sessionLog;
        int processedChunks = 0;
        int processedBytes = 0;
        long started = Stopwatch.GetTimestamp();
        try
        {
            while (logQueue.TryDequeue(out byte[]? chunk))
            {
                if (owner is not null)
                    DecrementPendingSessionLogBacklog(owner, chunk.Length);
                targetLog.RecordServerData(chunk);
                processedChunks++;
                processedBytes += chunk.Length;
            }
        }
        finally
        {
            RecordMtcPerf(owner, "sessionlog.drain.chunks", processedChunks);
            RecordMtcPerf(owner, "sessionlog.drain.bytes", processedBytes);
            RecordMtcPerfDuration(owner, "sessionlog.drain", started);
            if (owner is not null)
            {
                Interlocked.Exchange(ref owner.SessionLogDrainScheduled, 0);
                if (!logQueue.IsEmpty &&
                    Interlocked.Exchange(ref owner.SessionLogDrainScheduled, 1) == 0)
                {
                    ScheduleSessionLogDrain(owner);
                }
            }
            else
            {
                Interlocked.Exchange(ref _sessionLogDrainScheduled, 0);
                if (!logQueue.IsEmpty &&
                    Interlocked.Exchange(ref _sessionLogDrainScheduled, 1) == 0)
                {
                    ScheduleSessionLogDrain(owner);
                }
            }
        }
    }

    private void ScheduleSessionLogDrain(MtcTabPrototype? owner)
    {
        RecordMtcPerf(owner, "sessionlog.drain.schedule");
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(SessionLogDrainDelay).ConfigureAwait(false);
                DrainSessionLogChunks(owner);
            }
            catch
            {
                if (owner is not null)
                    Interlocked.Exchange(ref owner.SessionLogDrainScheduled, 0);
                else
                    Interlocked.Exchange(ref _sessionLogDrainScheduled, 0);
            }
        });
    }

    private void ClearPendingSessionLogChunks()
        => ClearPendingSessionLogChunks(ResolveCurrentMtcTabContext());

    private void ClearPendingSessionLogChunks(MtcTabPrototype? owner)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        var logQueue = owner?.PendingSessionLogChunks ?? _pendingSessionLogChunks;
        while (logQueue.TryDequeue(out byte[]? chunk))
        {
            if (owner is not null)
                DecrementPendingSessionLogBacklog(owner, chunk.Length);
        }

        if (owner is not null)
        {
            Interlocked.Exchange(ref owner.PendingSessionLogChunkCount, 0);
            Interlocked.Exchange(ref owner.PendingSessionLogByteCount, 0);
            Interlocked.Exchange(ref owner.SessionLogDrainScheduled, 0);
        }
        else
        {
            Interlocked.Exchange(ref _sessionLogDrainScheduled, 0);
        }
    }

    private static void DecrementPendingSessionLogBacklog(MtcTabPrototype ownerTab, int byteCount)
    {
        DecrementPendingSessionLogChunkCount(ownerTab);
        if (byteCount <= 0)
            return;

        while (true)
        {
            long current = Volatile.Read(ref ownerTab.PendingSessionLogByteCount);
            if (current <= 0)
                return;

            long next = Math.Max(0, current - byteCount);
            if (Interlocked.CompareExchange(ref ownerTab.PendingSessionLogByteCount, next, current) == current)
                return;
        }
    }

    private static void DecrementPendingSessionLogChunkCount(MtcTabPrototype ownerTab)
    {
        while (true)
        {
            int current = Volatile.Read(ref ownerTab.PendingSessionLogChunkCount);
            if (current <= 0)
                return;

            if (Interlocked.CompareExchange(ref ownerTab.PendingSessionLogChunkCount, current - 1, current) == current)
                return;
        }
    }

    private void QueuePausedTerminalChunk(byte[] chunk)
        => QueuePausedTerminalChunk(ResolveCurrentMtcTabContext(), chunk);

    private void QueuePausedTerminalChunk(MtcTabPrototype? owner, byte[] chunk)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        byte[] filteredChunk = FilterTerminalDisplayArtifacts(owner, chunk);
        if (filteredChunk.Length == 0)
            return;

        var copy = new byte[filteredChunk.Length];
        Buffer.BlockCopy(filteredChunk, 0, copy, 0, filteredChunk.Length);

        if (owner is not null)
        {
            lock (owner.TerminalDisplayArtifactSync)
            {
                owner.PausedTerminalChunks.Add(copy);
                Interlocked.Increment(ref owner.PausedTerminalChunkCount);
                Interlocked.Add(ref owner.PausedTerminalByteCount, copy.Length);
            }
            return;
        }

        lock (_pausedTerminalSync)
            _pausedTerminalChunks.Add(copy);
    }

    private void ClearPausedTerminalChunks()
        => ClearPausedTerminalChunks(ResolveCurrentMtcTabContext());

    private void ClearPausedTerminalChunks(MtcTabPrototype? owner)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        if (owner is not null)
        {
            lock (owner.TerminalDisplayArtifactSync)
            {
                owner.PausedTerminalChunks.Clear();
                Interlocked.Exchange(ref owner.PausedTerminalChunkCount, 0);
                Interlocked.Exchange(ref owner.PausedTerminalByteCount, 0);
            }
            return;
        }

        lock (_pausedTerminalSync)
            _pausedTerminalChunks.Clear();
    }

    private void FlushPausedTerminalChunksToDisplay()
        => FlushPausedTerminalChunksToDisplay(ResolveCurrentMtcTabContext());

    private void FlushPausedTerminalChunksToDisplay(MtcTabPrototype? owner)
    {
        owner = ResolveTerminalOwner(owner);
        if (owner is null)
            return;

        if (!IsMtcTabBackgroundContext(owner))
        {
            ExecuteInMtcTabBackgroundContext(owner, () => FlushPausedTerminalChunksToDisplay(owner));
            return;
        }

        bool replayed = false;

        while (true)
        {
            List<byte[]> pending;
            if (owner is not null)
            {
                lock (owner.TerminalDisplayArtifactSync)
                {
                    if (owner.PausedTerminalChunks.Count == 0)
                        break;

                    pending = new List<byte[]>(owner.PausedTerminalChunks);
                    owner.PausedTerminalChunks.Clear();
                    Interlocked.Exchange(ref owner.PausedTerminalChunkCount, 0);
                    Interlocked.Exchange(ref owner.PausedTerminalByteCount, 0);
                }
            }
            else
            {
                lock (_pausedTerminalSync)
                {
                    if (_pausedTerminalChunks.Count == 0)
                        break;

                    pending = new List<byte[]>(_pausedTerminalChunks);
                    _pausedTerminalChunks.Clear();
                }
            }

            var targetBuffer = owner?.Buffer ?? _buffer;
            var targetParser = owner?.Parser ?? _parser;
            using (targetBuffer.BeginUpdate())
            {
                foreach (byte[] chunk in pending)
                {
                    targetParser.Feed(chunk, chunk.Length);
                    replayed = true;
                }
            }
        }

        if (!replayed)
            return;

        bool promptOpen = HasMombotInteractiveStateFor(owner);
        if ((owner is null || owner.Id == _activeMtcTabId) && promptOpen)
            ExecuteInOptionalMtcTabSession(owner, () => RedrawMombotPrompt());
        (owner?.Buffer ?? _buffer).Dirty = true;
    }

}
