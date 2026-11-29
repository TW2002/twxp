using TWXProxy.Core;

var tests = new (string Name, Action Body)[]
{
    ("Mail replay cannot change live recorder state or prompt", MailReplayTests.QuotesDoNotChangeState),
    ("Fighter losses require whole reports, not embedded phrases", MailReplayTests.LossReportsMustBeWholeLines),
    ("Federation extern clears cached fighters immediately and persistently", FederationFighterEraseTests.ClearsAndPersists),
    ("Federation extern clears stale caches even without FIGSEC and is idempotent", FederationFighterEraseTests.StaleAndRepeated),
    ("Federation extern rejects communications, mines and invalid sectors", FederationFighterEraseTests.IgnoresUnrelated),
    ("READ preserves legacy bytes, blank lines, and EOF", ReadFileCacheTests.Semantics),
    ("READ reuses contents and notices changed, appended, deleted, and renamed files", ReadFileCacheTests.ReuseAndInvalidation),
    ("READ cache is bounded and isolated per game session", ReadFileCacheTests.BoundedAndIsolated),
    ("READ cache works in prepared VM", () => ReadFileCacheTests.Execute(true)),
    ("READ cache works in legacy VM", () => ReadFileCacheTests.Execute(false)),
    ("Sequential READ avoids reloading the whole file", ReadFileCacheTests.SequentialWorkload),
    ("CTS version-7 targeting preserves bytecode and downgrades start triggers", CtsTargetVersionTests.Run),
    ("Destroyed star port notice clears PORT.EXISTS in current sector", DestroyedStarPortNoticeClearsPortExists),
    ("Destroyed port display clears PORT.EXISTS and keeps dead marker", DestroyedPortDisplayClearsPortExists),
    ("Port CIM revives an all-zero construction-site record", PortCimRevivesAllZeroConstructionSite),
    ("Port CIM preserves known classes and the StarDock header", PortCimPreservesKnownClasses),
    ("Port CIM positive products immediately clear stale construction flags", PortConstructionTests.CimProductsClearConstruction),
    ("Port CIM all-zero stock and percentages mark construction without overwriting known days", PortConstructionTests.CimZeroStockMarksConstruction),
    ("Commerce report preserves a known StarDock class", CommerceReportPreservesStardockClass),
    ("Port construction records all eight classes and persists them", PortConstructionTests.RecordsAndPersists),
    ("Port construction ignores cancelled and incomplete attempts", PortConstructionTests.CancelledAndIncomplete),
    ("Port construction ignores comms and resets between attempts", PortConstructionTests.CommsAndReset),
    ("Port construction replays an optional captured builder run", PortConstructionTests.ReplayCapturedRun),
    ("Setting BUSTED stamps current bust date", SettingBustedStampsCurrentBustDate),
    ("Bust UTC timestamps are recorded and persisted", BustTimestampTests.StampsAndPersists),
    ("Repeated bust flags preserve timestamps and legacy records", BustTimestampTests.RepeatedWritesPreserveDates),
    ("Clearing busts removes UTC timestamp metadata", BustTimestampTests.ClearingRemovesMetadata),
    ("AutoRecorder sudden bust records dated bust", AutoRecorderSuddenBustRecordsDatedBust),
    ("AutoRecorder fake bust phrase records fake bust", AutoRecorderFakeBustPhraseRecordsFakeBust),
    ("AutoRecorder busted announcement preserves dated bust fields", AutoRecorderBustedAnnouncementPreservesDatedBustFields),
    ("ClearBustsBefore clears only previous dated busts", ClearBustsBeforeClearsOnlyPreviousDatedBusts),
    ("Ship status parser publishes latest slash sector and fighters", ShipStatusParserPublishesLatestSlashSectorAndFighters),
    ("Script constants use latest slash ship status", ScriptConstantsUseLatestSlashShipStatus),
    ("AutoRecorder prompt restores current sector after holo sector display", AutoRecorderPromptRestoresCurrentSectorAfterHoloSectorDisplay),
    ("AutoRecorder records generic alien trader labels", AutoRecorderRecordsGenericAlienTraderLabels),
    ("Sector planet strings preserve TWX27 shield markers through scans", PlanetDisplayParityTests.ScanPreservesDisplay),
    ("Planet updates preserve sector display class and shield markers", PlanetDisplayParityTests.UpdatesPreserveDisplay),
    ("Database open repairs legacy normalized shielded planet strings", PlanetDisplayParityTests.OpenRepairsShieldMarkers),
    ("Shield changes and fallback records keep safe sector planet strings", PlanetDisplayParityTests.ShieldChangesAndFallback),
    ("Reordering known planets does not duplicate sector display entries", PlanetDisplayParityTests.ReorderingDoesNotDuplicate),
    ("Completed empty sector display overrides interleaved planet refreshes", PlanetDisplayParityTests.EmptyDisplayClearsInterleavedSightings),
    ("Disabled debug categories do not construct interpolated messages", DisabledDebugCategoriesSkipInterpolation),
    ("Disabled debug categories allocate no interpolated messages", DisabledDebugCategoriesAllocateNothing),
    ("SETVAR avoids verbose source formatting when logging is off", SetVarAvoidsDisabledVerboseFormatting),
    ("Comma-formatted TWGS values are numeric", CommaFormattedTwxValuesAreNumeric),
    ("Nested script loads preserve configured script root", NestedScriptLoadsPreserveConfiguredScriptRoot),
    ("Delay-triggered halt removes script and emits stop event", DelayTriggeredHaltRemovesScriptAndEmitsStopEvent),
    ("Stopped prepared callback cannot execute or rearm triggers", () => ScriptLifetimeTests.StopDuringCallback(true)),
    ("Stopped legacy callback cannot execute or rearm triggers", () => ScriptLifetimeTests.StopDuringCallback(false)),
    ("Concurrent stops preserve unrelated prepared script and its timer", () => ScriptLifetimeTests.ConcurrentStopsPreserveOtherScript(true)),
    ("Concurrent stops preserve unrelated legacy script and its timer", () => ScriptLifetimeTests.ConcurrentStopsPreserveOtherScript(false)),
    ("Prompt probe rearms line trigger after partial prompt handler", PromptProbeRearmsLineTriggerAfterPartialPromptHandler),
    ("Prompt probe fires only once across partial and complete views of one line", PromptProbeFiresOnlyOncePerLine),
    ("Distinct prompt probes can fire on one unterminated line", DistinctPromptProbesFireOnOneLine),
    ("SETSTRIGGER only fires at text start", SetSTriggerOnlyFiresAtTextStart),
    ("SWAITON macro and decompiler preserve version-8 start matching", SWaitOnTests.CompileAndRoundTrip),
    ("SWAITON matches line starts in prepared VM", () => SWaitOnTests.Execute(true)),
    ("SWAITON matches line starts in legacy VM", () => SWaitOnTests.Execute(false)),
    ("SETSLINETRIGGER only fires at line start", SetSLineTriggerOnlyFiresAtLineStart),
    ("Program events serialize behind active script callbacks", ScriptSuspensionTests.SerializesProgramEvents),
    ("GameInstance dispatches Connection Lost without host mediation", ScriptSuspensionTests.GameInstanceDispatchesConnectionLost),
    ("GETSECTOR refreshes flat warp array fields", GetSectorRefreshesFlatWarpArrayFields),
    ("GETSECTOR refreshes namespaced self target warp fields", GetSectorRefreshesNamespacedSelfTargetWarpFields),
    ("GETSECTOR namespaced record warp fields stay stable", GetSectorNamespacedRecordWarpFieldsStayStable),
    ("SECTOR.WARPS uses current dynamic index after GETSECTOR", SectorWarpsUsesCurrentDynamicIndexAfterGetSector),
    ("AutoRecorder records warps above UInt16 range", AutoRecorderRecordsWarpsAboveUInt16Range),
    ("AutoRecorder marks successful ether probe headers explored immediately", EtherProbeExplorationTests.SuccessfulHeaders),
    ("AutoRecorder preserves exploration when an ether probe is destroyed", EtherProbeExplorationTests.DestroyedProbe),
    ("AutoRecorder limp scan avoids full-universe sector parameter writes", AutoRecorderLimpScanAvoidsFullUniverseSectorParameterWrites),
    ("AutoRecorder armid scan avoids full-universe sector parameter writes", AutoRecorderArmidScanAvoidsFullUniverseSectorParameterWrites),
    ("AutoRecorder fighter scan avoids full-universe sector parameter writes", AutoRecorderFighterScanAvoidsFullUniverseSectorParameterWrites),
    ("Sector save updates reverse warps without copying the universe", SectorSaveAvoidsUniverseSnapshot),
    ("Sector planet lookup avoids copying the planet registry", PlanetLookupAvoidsRegistrySnapshot),
    ("Reachable-sector BFS preserves order without per-sector allocations", ReachableSectorBfsAvoidsPerSectorAllocations),
    ("Shortest paths preserve warp order without universe-sized allocations", ShortestPathAvoidsUniverseAllocations),
    ("Static array leaves do not retain empty child lists", StaticArrayLeavesAvoidEmptyLists),
    ("Repeated script labels reuse bounded normalized names", ScriptLabelLookupAvoidsRepeatedAllocations),
    ("AutoRecorder scan shorthand stores expanded counts", AutoRecorderScanShorthandStoresExpandedCounts),
    ("AutoRecorder corporate planet scan reconciles planet locations", AutoRecorderCorporatePlanetScanReconcilesPlanetLocations),
    ("AutoRecorder personal planet scan reconciles planet locations", AutoRecorderPersonalPlanetScanReconcilesPlanetLocations),
    ("AutoRecorder records planet construction status", AutoRecorderRecordsPlanetConstructionStatus),
    ("AutoRecorder records and persists planet colonists", AutoRecorderRecordsAndPersistsPlanetColonists),
    ("Planet treasuries persist exact Int64 values and known zero", PlanetTreasuryTests.PersistenceAndHelper),
    ("Treasuries follow confirmed landings and transfer balances", PlanetTreasuryTests.LandingsAndTransfers),
    ("Treasury parsing rejects invalid data and stale identities", PlanetTreasuryTests.InvalidAndUnattributed),
    ("Planet scans preserve exact treasury balances", PlanetTreasuryTests.ScansPreserveTreasury),
    ("Old XDB planet records upgrade with unknown treasuries", PlanetTreasuryTests.LegacyDatabases),
    ("Stale database handle cannot overwrite reset database", StaleDatabaseHandleCannotOverwriteResetDatabase),
    ("Sector parameter scans can run high-volume local work", SectorParameterScansCanRunHighVolumeLocalWork),
    ("High-volume local loops can complete", HighVolumeLocalLoopsCanComplete),
    ("Top-level return terminates without a script error", TopLevelReturnTerminatesWithoutScriptError),
    ("Game file lock inspection reports stale PID", GameFileLockInspectionReportsStalePid),
    ("Game file lock stale removal deletes lock", GameFileLockStaleRemovalDeletesLock),
    ("Game idle keepalive uses only Telnet control bytes", GameIdleKeepaliveUsesTelnetControlBytes),
    ("Game idle keepalive reaches server socket", GameIdleKeepaliveReachesServerSocket),
    ("Game idle keepalive runs after queued server send", GameIdleKeepaliveRunsAfterQueuedServerSend),
    ("Bot response follows submitted Enter on immediate send", () => ServerSendOrderingTests.Run("immediate")),
    ("Bot response follows submitted Enter on queued send", () => ServerSendOrderingTests.Run("queued")),
    ("Bot response follows submitted Enter on fast send", () => ServerSendOrderingTests.Run("fast")),
    ("Proxy accepts external clients by default", ProxyAcceptsExternalClientsByDefault),
    ("New clients do not enter streaming mode automatically", NewClientsDoNotEnterStreamingModeAutomatically),
    ("Variable reset clears pending saves and stale backup", VariableResetClearsPendingSavesAndStaleBackup),
};

int failed = 0;
foreach ((string name, Action body) in tests)
{
    try
    {
        body();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {name}: {ex}");
    }
}

return failed == 0 ? 0 : 1;

static void DestroyedStarPortNoticeClearsPortExists()
{
    using var fixture = DatabaseFixture.Create();
    SeedLivePort(fixture.Database, 3554);

    var recorder = new AutoRecorder();
    recorder.RecordLine("Command [TL=00:00:00]:[3554] (?=Help)? : ");
    recorder.RecordLine("You destroyed the Star Port!");

    AssertDestroyedPort(fixture.Database, 3554);
}

static void GameIdleKeepaliveUsesTelnetControlBytes()
{
    if (GameInstance.DefaultGameIdleKeepaliveIntervalSeconds != 30)
        throw new InvalidOperationException($"Expected default keepalive interval 30 seconds, got {GameInstance.DefaultGameIdleKeepaliveIntervalSeconds}.");

    var field = typeof(GameInstance).GetField(
        "GameIdleKeepaliveBytes",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
    if (field?.GetValue(null) is not byte[] bytes)
        throw new InvalidOperationException("Could not inspect GameIdleKeepaliveBytes.");

    byte[] expected = [0xFF, 0xF1];
    if (!bytes.SequenceEqual(expected))
    {
        string actual = string.Join(" ", bytes.Select(b => b.ToString("X2")));
        throw new InvalidOperationException($"Expected Telnet NOP bytes FF F1 with no game input, got {actual}.");
    }
}

static void GameIdleKeepaliveReachesServerSocket()
{
    RunGameIdleKeepaliveReachesServerSocketAsync().GetAwaiter().GetResult();
}

static async Task RunGameIdleKeepaliveReachesServerSocketAsync()
{
    byte[] expected = [0xFF, 0xF1];
    using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

    using var game = new GameInstance("keepalive-socket-test", "127.0.0.1", port, 0)
    {
        GameIdleKeepaliveIntervalSeconds = 5,
    };
    using var clientOutput = new MemoryStream();
    using var clientInput = new BlockingReadStream();
    game.ConnectDirectClient(clientOutput, clientInput);

    Task<System.Net.Sockets.TcpClient> acceptTask = listener.AcceptTcpClientAsync();
    await game.ConnectToServerAsync();

    using System.Net.Sockets.TcpClient serverClient = await acceptTask;
    await using System.Net.Sockets.NetworkStream serverStream = serverClient.GetStream();

    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    var received = new List<byte>();
    byte[] buffer = new byte[64];

    while (!cts.IsCancellationRequested)
    {
        int read;
        try
        {
            read = await serverStream.ReadAsync(buffer, cts.Token);
        }
        catch (OperationCanceledException)
        {
            break;
        }

        if (read <= 0)
            break;

        for (int i = 0; i < read; i++)
            received.Add(buffer[i]);

        if (ContainsSequence(received, expected))
            return;
    }

    string actual = string.Join(" ", received.Select(b => b.ToString("X2")));
    throw new InvalidOperationException($"Expected keepalive sequence FF F1 to reach server socket, got {actual}.");
}

static void GameIdleKeepaliveRunsAfterQueuedServerSend()
{
    RunGameIdleKeepaliveRunsAfterQueuedServerSendAsync().GetAwaiter().GetResult();
}

static async Task RunGameIdleKeepaliveRunsAfterQueuedServerSendAsync()
{
    byte[] expected = [0xFF, 0xF1];
    using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

    using var game = new GameInstance("keepalive-pump-test", "127.0.0.1", port, 0)
    {
        GameIdleKeepaliveIntervalSeconds = 5,
    };
    using var clientOutput = new MemoryStream();
    using var clientInput = new BlockingReadStream();
    game.ConnectDirectClient(clientOutput, clientInput);

    Task<System.Net.Sockets.TcpClient> acceptTask = listener.AcceptTcpClientAsync();
    await game.ConnectToServerAsync();

    using System.Net.Sockets.TcpClient serverClient = await acceptTask;
    await using System.Net.Sockets.NetworkStream serverStream = serverClient.GetStream();

    var lockField = typeof(GameInstance).GetField(
        "_serverSendLock",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
    if (lockField?.GetValue(game) is not SemaphoreSlim serverSendLock)
        throw new InvalidOperationException("Could not inspect server send lock.");

    serverSendLock.Wait();
    try
    {
        await game.SendToServerAsync([0x41]);
    }
    finally
    {
        serverSendLock.Release();
    }

    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(9));
    var received = new List<byte>();
    byte[] buffer = new byte[64];

    while (!cts.IsCancellationRequested)
    {
        int read;
        try
        {
            read = await serverStream.ReadAsync(buffer, cts.Token);
        }
        catch (OperationCanceledException)
        {
            break;
        }

        if (read <= 0)
            break;

        for (int i = 0; i < read; i++)
            received.Add(buffer[i]);

        if (ContainsSequence(received, expected))
            return;
    }

    string actual = string.Join(" ", received.Select(b => b.ToString("X2")));
    throw new InvalidOperationException($"Expected keepalive after queued send pump, got {actual}.");
}

static bool ContainsSequence(IReadOnlyList<byte> data, IReadOnlyList<byte> sequence)
{
    if (sequence.Count == 0 || data.Count < sequence.Count)
        return false;

    for (int i = 0; i <= data.Count - sequence.Count; i++)
    {
        bool match = true;
        for (int j = 0; j < sequence.Count; j++)
        {
            if (data[i + j] != sequence[j])
            {
                match = false;
                break;
            }
        }

        if (match)
            return true;
    }

    return false;
}

static void VariableResetClearsPendingSavesAndStaleBackup()
{
    string dir = Path.Combine(Path.GetTempPath(), "twx-var-reset-" + Guid.NewGuid().ToString("N"));
    string path = Path.Combine(dir, "variables.json");
    string backupPath = path + ".bak";

    try
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(path, "{\"$ZTMMAX\":\"100000\"}");
        File.WriteAllText(backupPath, "{\"$ZTMMAX\":\"100000\"}");

        var store = new DebouncedGameVariableStore(TimeSpan.FromMilliseconds(25));
        store.RequestSave(path, new Dictionary<string, string> { ["$ZTMMAX"] = "100000" }, backupPath);
        store.ResetAsync(path, new Dictionary<string, string>(), backupPath).GetAwaiter().GetResult();

        if (File.Exists(backupPath))
            throw new InvalidOperationException("Expected reset to remove the stale variables backup before the next load.");

        Dictionary<string, string> variables = GameVariableStore.LoadAsync(path, backupPath).GetAwaiter().GetResult();
        if (variables.ContainsKey("$ZTMMAX"))
            throw new InvalidOperationException("Expected reset variables to stay empty after a pending stale save.");

        Dictionary<string, string> backupVariables = GameVariableStore.LoadAsync(backupPath).GetAwaiter().GetResult();
        if (backupVariables.ContainsKey("$ZTMMAX"))
            throw new InvalidOperationException("Expected any recreated backup to contain reset variables, not stale variables.");
    }
    finally
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}

static void NewClientsDoNotEnterStreamingModeAutomatically()
{
    using var game = new GameInstance("stream-test", "127.0.0.1", 23, 0);
    game.StreamEnabled = true;

    var method = typeof(GameInstance).GetMethod(
        "DetermineClientType",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        ?? throw new InvalidOperationException("Could not inspect DetermineClientType.");

    object? result = method.Invoke(game, new object[] { "203.0.113.25", false });
    if (result is not ClientType type)
        throw new InvalidOperationException("DetermineClientType did not return a client type.");

    if (type != ClientType.Mute)
        throw new InvalidOperationException($"Expected non-standard clients to default to VIEW ONLY, got {type}.");
}

static void ProxyAcceptsExternalClientsByDefault()
{
    using var game = new GameInstance("accept-external-test", "127.0.0.1", 23, 0);

    if (!game.AcceptExternal)
        throw new InvalidOperationException("Expected AcceptExternal to default to true.");
}

static void DestroyedPortDisplayClearsPortExists()
{
    using var fixture = DatabaseFixture.Create();
    SeedLivePort(fixture.Database, 3554);

    var recorder = new AutoRecorder();
    recorder.RecordLine("Sector  : 3554 in uncharted space.");
    recorder.RecordLine("Ports   : Scanners indicate massive debris and heavy");

    AssertDestroyedPort(fixture.Database, 3554);
}

static void SeedLivePort(ModDatabase database, int sectorNumber)
{
    SectorData sector = database.GetSector(sectorNumber)
        ?? throw new InvalidOperationException($"Sector {sectorNumber} was not created.");

    sector.SectorPort = new Port
    {
        Name = "Existing Port",
        ClassIndex = 4,
        Dead = false,
        Update = DateTime.Now.AddDays(-1),
    };
    database.SaveSector(sector);
}

static void PortCimRevivesAllZeroConstructionSite()
{
    using var fixture = DatabaseFixture.Create();
    SectorData sector = fixture.Database.GetSector(401)
        ?? throw new InvalidOperationException("Sector 401 was not created.");
    sector.SectorPort = new Port
    {
        Dead = true,
        Update = DateTime.Now.AddDays(-1),
    };
    fixture.Database.SaveSector(sector);

    var recorder = new AutoRecorder();
    recorder.RecordLine(":");
    recorder.RecordLine("  401      0   0% -    0   0% -    0   0% ");

    Port port = fixture.Database.GetSector(401)?.SectorPort
        ?? throw new InvalidOperationException("Expected CIM to create a live port record.");
    if (port.Dead)
        throw new InvalidOperationException("Expected CIM observation to clear the stale destroyed-port marker.");
    if (port.Name != "???" || port.ClassIndex != 3)
        throw new InvalidOperationException($"Expected class-3 CIM port, got name='{port.Name}' class={port.ClassIndex}.");
    if (port.ProductAmount.Values.Any(amount => amount != 0) ||
        port.ProductPercent.Values.Any(percent => percent != 0))
        throw new InvalidOperationException("Expected all-zero construction-site amounts and percentages to persist.");
}

static void PortCimPreservesKnownClasses()
{
    using var fixture = DatabaseFixture.Create();
    ModDatabase database = fixture.Database;
    SectorData dock = database.GetSector(2849)!;
    dock.SectorPort = new Port { Name = "Stargate Alpha I", ClassIndex = 9 };
    database.SaveSector(dock);
    SectorData ordinary = database.GetSector(500)!;
    ordinary.SectorPort = new Port { Name = "Known Port", ClassIndex = 4 };
    database.SaveSector(ordinary);
    SectorData alpha = database.GetSector(966)!;
    alpha.SectorPort = new Port { Name = "Alpha Centauri", ClassIndex = 0 };
    database.SaveSector(alpha);

    var recorder = new AutoRecorder();
    recorder.RecordLine(":");
    recorder.RecordLine("  2849      0   0% -    0   0% -    0   0% ");
    recorder.RecordLine("   500      0   0% -    0   0% -    0   0% ");
    recorder.RecordLine("   966      0   0% -    0   0% -    0   0% ");

    if (database.GetSector(2849)?.SectorPort is not { ClassIndex: 9 } updatedDock ||
        !updatedDock.BuyProduct[ProductType.Organics] ||
        !updatedDock.BuyProduct[ProductType.Equipment] ||
        database.GetSector(500)?.SectorPort?.ClassIndex != 4 ||
        database.GetSector(966)?.SectorPort?.ClassIndex != 0 ||
        database.DBHeader.StarDock != 2849 ||
        database.DBHeader.AlphaCentauri != 966)
        throw new InvalidOperationException("CIM commodity data overwrote a known port class or StarDock location.");

    database.SaveDatabase();
    database.CloseDatabase();
    database.OpenDatabase(fixture.DatabasePath);
    if (database.DBHeader.StarDock != 2849 || database.GetSector(2849)?.SectorPort?.ClassIndex != 9 ||
        database.DBHeader.AlphaCentauri != 966 || database.GetSector(966)?.SectorPort?.ClassIndex != 0)
        throw new InvalidOperationException("Reloading the database lost StarDock after a port CIM scan.");
}

static void CommerceReportPreservesStardockClass()
{
    using var fixture = DatabaseFixture.Create();
    ModDatabase database = fixture.Database;
    SectorData dock = database.GetSector(2849)!;
    dock.SectorPort = new Port { Name = "Stargate Alpha I", ClassIndex = 9 };
    database.SaveSector(dock);

    var recorder = new AutoRecorder();
    recorder.RecordLine("Command [TL=00:00:00]:[2849] (?=Help)? :");
    recorder.RecordLine("Commerce report for Stargate Alpha I:");
    recorder.RecordLine("Fuel Ore   Selling   1600    100%       0");
    recorder.RecordLine("Organics   Buying    1630    100%       0");
    recorder.RecordLine("Equipment  Buying    2310    100%       0");

    if (database.GetSector(2849)?.SectorPort is not { ClassIndex: 9 } updatedDock ||
        updatedDock.ProductAmount[ProductType.Equipment] != 2310 ||
        database.DBHeader.StarDock != 2849)
        throw new InvalidOperationException("Commerce report commodity data overwrote StarDock's port class.");
}

static void SeedFriendlyLimpet(ModDatabase database, int sectorNumber, int quantity)
{
    SectorData sector = database.GetSector(sectorNumber)
        ?? throw new InvalidOperationException($"Sector {sectorNumber} was not created.");

    sector.MinesLimpet.Quantity = quantity;
    sector.MinesLimpet.Owner = "belong to your Corp";
    database.SaveSector(sector);
}

static void SeedFriendlyArmid(ModDatabase database, int sectorNumber, int quantity)
{
    SectorData sector = database.GetSector(sectorNumber)
        ?? throw new InvalidOperationException($"Sector {sectorNumber} was not created.");

    sector.MinesArmid.Quantity = quantity;
    sector.MinesArmid.Owner = "belong to your Corp";
    database.SaveSector(sector);
}

static void SeedFriendlyFighter(ModDatabase database, int sectorNumber, int quantity, FighterType type)
{
    SectorData sector = database.GetSector(sectorNumber)
        ?? throw new InvalidOperationException($"Sector {sectorNumber} was not created.");

    sector.Fighters.Quantity = quantity;
    sector.Fighters.Owner = "belong to your Corp";
    sector.Fighters.FigType = type;
    database.SaveSector(sector);
}

static void AssertDestroyedPort(ModDatabase database, int sectorNumber)
{
    SectorData sector = database.GetSector(sectorNumber)
        ?? throw new InvalidOperationException($"Sector {sectorNumber} was not found.");

    if (sector.SectorPort == null)
        throw new InvalidOperationException("Expected a dead port marker, got no port record.");

    if (!sector.SectorPort.Dead)
        throw new InvalidOperationException("Expected destroyed port to be marked dead.");

    if (!string.IsNullOrEmpty(sector.SectorPort.Name))
        throw new InvalidOperationException($"Expected PORT.EXISTS false via empty port name, got '{sector.SectorPort.Name}'.");

    if (sector.SectorPort.ClassIndex != 0)
        throw new InvalidOperationException($"Expected port class to be cleared, got {sector.SectorPort.ClassIndex}.");
}

static void SettingBustedStampsCurrentBustDate()
{
    using var fixture = DatabaseFixture.Create();

    fixture.Database.SetSectorVar(1234, DatabaseConstants.BustParameterName, "true");

    string busted = fixture.Database.GetSectorVar(1234, DatabaseConstants.BustParameterName);
    if (!string.Equals(busted, "true", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException($"Expected BUSTED=true, got '{busted}'.");

    string bustDate = fixture.Database.GetSectorVar(1234, DatabaseConstants.BustDateParameterName);
    string today = DateTime.Now.ToString("yyyy-MM-dd");
    if (!string.Equals(bustDate, today, StringComparison.Ordinal))
        throw new InvalidOperationException($"Expected BUSTDATE={today}, got '{bustDate}'.");
}

static void AutoRecorderSuddenBustRecordsDatedBust()
{
    using var fixture = DatabaseFixture.Create();

    var recorder = new AutoRecorder();
    recorder.RecordLine("Command [TL=00:00:00]:[2468] (?=Help)? : ");
    recorder.RecordLine("Suddenly you're Busted!");

    string busted = fixture.Database.GetSectorVar(2468, DatabaseConstants.BustParameterName);
    if (busted != "1")
        throw new InvalidOperationException($"Expected BUSTED=1, got '{busted}'.");

    string bustDate = fixture.Database.GetSectorVar(2468, DatabaseConstants.BustDateParameterName);
    string today = DateTime.Now.ToString("yyyy-MM-dd");
    if (!string.Equals(bustDate, today, StringComparison.Ordinal))
        throw new InvalidOperationException($"Expected BUSTDATE={today}, got '{bustDate}'.");
}

static void AutoRecorderFakeBustPhraseRecordsFakeBust()
{
    using var fixture = DatabaseFixture.Create();

    var recorder = new AutoRecorder();
    recorder.RecordLine("Command [TL=00:00:00]:[2468] (?=Help)? : ");
    recorder.RecordLine("(You suddenly remember that you were caught stealing here before)");

    string busted = fixture.Database.GetSectorVar(2468, DatabaseConstants.BustParameterName);
    if (busted != "1")
        throw new InvalidOperationException($"Expected BUSTED=1, got '{busted}'.");

    string fakeBust = fixture.Database.GetSectorVar(2468, DatabaseConstants.FakeBustParameterName);
    if (fakeBust != "1")
        throw new InvalidOperationException($"Expected FAKEBUST=1, got '{fakeBust}'.");
}

static void AutoRecorderBustedAnnouncementPreservesDatedBustFields()
{
    using var fixture = DatabaseFixture.Create();

    string today = DateTime.Now.ToString("yyyy-MM-dd");
    fixture.Database.SetSectorVar(3210, DatabaseConstants.BustParameterName, "1");
    fixture.Database.SetSectorVar(3210, DatabaseConstants.FakeBustParameterName, "1");
    fixture.Database.SetSectorVar(3210, DatabaseConstants.BustDateParameterName, today);

    var recorder = new AutoRecorder();
    recorder.RecordLine("R <SS>[Busted:3210]<SS>");

    if (fixture.Database.GetSectorVar(3210, DatabaseConstants.BustParameterName) != "1" ||
        fixture.Database.GetSectorVar(3210, DatabaseConstants.FakeBustParameterName) != "1" ||
        fixture.Database.GetSectorVar(3210, DatabaseConstants.BustDateParameterName) != today)
    {
        throw new InvalidOperationException("Expected subspace busted announcement to preserve MTC dated bust fields.");
    }
}

static void ClearBustsBeforeClearsOnlyPreviousDatedBusts()
{
    using var fixture = DatabaseFixture.Create();

    fixture.Database.SetSectorVar(101, DatabaseConstants.BustParameterName, "1");
    fixture.Database.SetSectorVar(101, DatabaseConstants.FakeBustParameterName, "1");
    fixture.Database.SetSectorVar(101, DatabaseConstants.BustDateParameterName, DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd"));

    fixture.Database.SetSectorVar(102, DatabaseConstants.BustParameterName, "1");
    fixture.Database.SetSectorVar(102, DatabaseConstants.FakeBustParameterName, "1");
    fixture.Database.SetSectorVar(102, DatabaseConstants.BustDateParameterName, DateTime.Now.ToString("yyyy-MM-dd"));

    fixture.Database.SetSectorVar(103, DatabaseConstants.BustParameterName, "1");
    fixture.Database.SetSectorVar(103, DatabaseConstants.BustDateParameterName, string.Empty);

    int cleared = fixture.Database.ClearBustsBefore(DateTime.Now);
    if (cleared != 1)
        throw new InvalidOperationException($"Expected to clear 1 old bust, cleared {cleared}.");

    if (!string.IsNullOrEmpty(fixture.Database.GetSectorVar(101, DatabaseConstants.BustParameterName)) ||
        !string.IsNullOrEmpty(fixture.Database.GetSectorVar(101, DatabaseConstants.FakeBustParameterName)) ||
        !string.IsNullOrEmpty(fixture.Database.GetSectorVar(101, DatabaseConstants.BustDateParameterName)))
    {
        throw new InvalidOperationException("Expected previous-day bust fields to be cleared.");
    }

    if (fixture.Database.GetSectorVar(102, DatabaseConstants.BustParameterName) != "1")
        throw new InvalidOperationException("Expected today's dated bust to remain.");

    if (fixture.Database.GetSectorVar(103, DatabaseConstants.BustParameterName) != "1")
        throw new InvalidOperationException("Expected undated bust to remain.");
}

static void ShipStatusParserPublishesLatestSlashSectorAndFighters()
{
    var parser = new ShipInfoParser();
    ShipStatus? last = null;
    parser.Updated += status => last = CloneStatus(status);

    FeedLoggedSlashStatusToParser(parser, sector: 12016, fighters: 253480);
    FeedLoggedSlashStatusToParser(parser, sector: 8822, fighters: 253471);

    if (last == null)
        throw new InvalidOperationException("Expected slash parser to publish a ship status update.");

    if (last.CurrentSector != 8822)
        throw new InvalidOperationException($"Expected current sector 8822, got {last.CurrentSector}.");

    if (last.Fighters != 253471)
        throw new InvalidOperationException($"Expected fighters 253471, got {last.Fighters}.");
}

static void ScriptConstantsUseLatestSlashShipStatus()
{
    var context = new TwxRuntimeContext("script-constants-slash-status-test");
    using var scope = GlobalModules.UseRuntimeContext(context);
    using var game = new GameInstance(
        "script-constants-slash-status-test",
        "127.0.0.1",
        0,
        0,
        runtimeContext: context);
    ScriptRef.SetActiveGameInstance(context, game);

    try
    {
        FeedLoggedSlashStatusToGame(game, sector: 12016, fighters: 253480);
        FeedLoggedSlashStatusToGame(game, sector: 8822, fighters: 253471);

        var scriptRef = new ScriptRef();
        string currentFighters = ReadSysConst(scriptRef, "CURRENTFIGHTERS");

        if (currentFighters != "253471")
            throw new InvalidOperationException($"Expected CURRENTFIGHTERS=253471, got {currentFighters}.");
    }
    finally
    {
        ScriptRef.SetActiveGameInstance(context, null);
    }
}

static void AutoRecorderPromptRestoresCurrentSectorAfterHoloSectorDisplay()
{
    using var fixture = DatabaseFixture.Create();

    var recorder = GlobalModules.CurrentContext.AutoRecorder;
    recorder.ResetState("core-test");
    recorder.RecordLine("Command [TL=00:00:00]:[12016] (?=Help)? : ");
    recorder.RecordLine("Sector  : 12016 in uncharted space.");
    recorder.RecordLine("Sector  : 13592 in uncharted space.");
    recorder.RecordLine("Sector  : 8822 in uncharted space.");
    recorder.ProcessPrompt("Command [TL=00:00:00]:[8822] (?=Help)? : ");

    if (recorder.CurrentSector != 8822)
        throw new InvalidOperationException($"Expected AutoRecorder current sector 8822, got {recorder.CurrentSector}.");

    if (ScriptRef.GetCurrentSector() != 8822)
        throw new InvalidOperationException($"Expected CURRENTSECTOR source 8822, got {ScriptRef.GetCurrentSector()}.");
}

static void AutoRecorderRecordsGenericAlienTraderLabels()
{
    using var fixture = DatabaseFixture.Create(sectors: 20000);

    var recorder = new AutoRecorder();
    recorder.RecordLine("Sector  : 15116 in uncharted space.");
    recorder.RecordLine("SubterFu: Chief Warrant Officer Puqu Ciomaq, w/ 37,601 ftrs,");
    recorder.RecordLine("          in Oveih Vefichum (Unknown Subterfuge Enterra)");
    recorder.RecordLine("Warps to Sector(s) :  4072 - 6716 - 8717 - 19031");

    SectorData sector = fixture.Database.GetSector(15116)
        ?? throw new InvalidOperationException("Expected sector 15116 to exist.");

    if (sector.Traders.Count != 1)
        throw new InvalidOperationException($"Expected 1 trader for generic alien label, got {sector.Traders.Count}.");

    Trader trader = sector.Traders[0];
    if (trader.DisplayLabel != "SubterFu")
        throw new InvalidOperationException($"Expected label SubterFu, got '{trader.DisplayLabel}'.");
    if (trader.Name != "Chief Warrant Officer Puqu Ciomaq")
        throw new InvalidOperationException($"Expected alien trader name, got '{trader.Name}'.");
    if (trader.Fighters != 37601)
        throw new InvalidOperationException($"Expected 37601 fighters, got {trader.Fighters}.");
    if (trader.ShipName != "Oveih Vefichum")
        throw new InvalidOperationException($"Expected ship name Oveih Vefichum, got '{trader.ShipName}'.");
    if (trader.ShipType != "Unknown Subterfuge Enterra")
        throw new InvalidOperationException($"Expected ship type Unknown Subterfuge Enterra, got '{trader.ShipType}'.");
}

static void FeedLoggedSlashStatusToParser(ShipInfoParser parser, int sector, int fighters)
{
    parser.FeedLine($" Sect {sector}\u00B3Turns 0\u00B3Creds 37,710,864\u00B3Figs {fighters:N0}\u00B3Shlds 0\u00B3Hlds 230\u00B3Ore 230");
    parser.FeedLine(" Org 0\u00B3Equ 0\u00B3Col 0\u00B3Phot 0\u00B3Armd 255\u00B3Lmpt 255\u00B3GTorp 15\u00B3TWarp 2\u00B3Clks 0\u00B3Beacns 0");
    parser.FeedLine(" AtmDt 15\u00B3Crbo 14,000\u00B3EPrb 0\u00B3MDis 40\u00B3PsPrb No\u00B3PlScn Yes\u00B3LRS Holo");
    parser.FeedLine(" Aln -2,943,163\u00B3Exp 2,385,446\u00B3Corp 5\u00B3Ship 75 Some Ship");
}

static void FeedLoggedSlashStatusToGame(GameInstance game, int sector, int fighters)
{
    game.FeedShipStatusLine($" Sect {sector}\u00B3Turns 0\u00B3Creds 37,710,864\u00B3Figs {fighters:N0}\u00B3Shlds 0\u00B3Hlds 230\u00B3Ore 230");
    game.FeedShipStatusLine(" Org 0\u00B3Equ 0\u00B3Col 0\u00B3Phot 0\u00B3Armd 255\u00B3Lmpt 255\u00B3GTorp 15\u00B3TWarp 2\u00B3Clks 0\u00B3Beacns 0");
    game.FeedShipStatusLine(" AtmDt 15\u00B3Crbo 14,000\u00B3EPrb 0\u00B3MDis 40\u00B3PsPrb No\u00B3PlScn Yes\u00B3LRS Holo");
    game.FeedShipStatusLine(" Aln -2,943,163\u00B3Exp 2,385,446\u00B3Corp 5\u00B3Ship 75 Some Ship");
}

static string ReadSysConst(ScriptRef scriptRef, string name)
{
    int index = scriptRef.FindSysConst(name);
    if (index < 0)
        throw new InvalidOperationException($"System constant {name} was not found.");

    return scriptRef.GetSysConst(index).Read(Array.Empty<string>());
}

static ShipStatus CloneStatus(ShipStatus status) => new()
{
    CurrentSector = status.CurrentSector,
    Fighters = status.Fighters,
};

static void DisabledDebugCategoriesSkipInterpolation()
{
    TwxRuntimeContext context = GlobalModules.CurrentContext;
    bool originalDebug = context.DebugMode;
    bool originalTrigger = context.TriggerDebugMode;
    bool originalScriptTrace = context.ScriptTraceDebugMode;
    bool originalPersistence = context.VariablePersistenceDebugMode;
    bool originalAutoRecorder = context.AutoRecorderDebugMode;
    bool originalPortHaggle = GlobalModules.PortHaggleDebugMode;
    bool originalPlanetHaggle = GlobalModules.PlanetHaggleDebugMode;

    try
    {
        context.DebugMode = false;
        context.TriggerDebugMode = false;
        context.ScriptTraceDebugMode = false;
        context.VariablePersistenceDebugMode = false;
        context.AutoRecorderDebugMode = false;
        GlobalModules.PortHaggleDebugMode = false;
        GlobalModules.PlanetHaggleDebugMode = false;

        var probe = new InterpolationProbe();
        GlobalModules.DebugLog($"debug {probe}");
        GlobalModules.TriggerDebugLog($"trigger {probe}");
        GlobalModules.ScriptTraceDebugLog($"trace {probe}");
        GlobalModules.VariablePersistenceDebugLog($"persistence {probe}");
        GlobalModules.AutoRecorderDebugLog($"recorder {probe}");
        GlobalModules.PortHaggleDebug($"port {probe}");
        GlobalModules.PlanetHaggleDebug($"planet {probe}");

        if (probe.FormatCount != 0)
            throw new InvalidOperationException($"Disabled logging formatted {probe.FormatCount} values.");
    }
    finally
    {
        context.DebugMode = originalDebug;
        context.TriggerDebugMode = originalTrigger;
        context.ScriptTraceDebugMode = originalScriptTrace;
        context.VariablePersistenceDebugMode = originalPersistence;
        context.AutoRecorderDebugMode = originalAutoRecorder;
        GlobalModules.PortHaggleDebugMode = originalPortHaggle;
        GlobalModules.PlanetHaggleDebugMode = originalPlanetHaggle;
    }
}

static void DisabledDebugCategoriesAllocateNothing()
{
    TwxRuntimeContext context = GlobalModules.CurrentContext;
    bool originalDebug = context.DebugMode;
    bool originalTrigger = context.TriggerDebugMode;
    bool originalScriptTrace = context.ScriptTraceDebugMode;
    bool originalPersistence = context.VariablePersistenceDebugMode;
    bool originalAutoRecorder = context.AutoRecorderDebugMode;

    try
    {
        context.DebugMode = false;
        context.TriggerDebugMode = false;
        context.ScriptTraceDebugMode = false;
        context.VariablePersistenceDebugMode = false;
        context.AutoRecorderDebugMode = false;

        LogDisabledIteration(0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
            LogDisabledIteration(i);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        if (allocated != 0)
            throw new InvalidOperationException($"Disabled interpolated logging allocated {allocated} bytes.");
    }
    finally
    {
        context.DebugMode = originalDebug;
        context.TriggerDebugMode = originalTrigger;
        context.ScriptTraceDebugMode = originalScriptTrace;
        context.VariablePersistenceDebugMode = originalPersistence;
        context.AutoRecorderDebugMode = originalAutoRecorder;
    }
}

static void SetVarAvoidsDisabledVerboseFormatting()
{
    var method = typeof(ScriptRef).GetMethod(
        "CmdSetVar", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
        ?? throw new InvalidOperationException("SETVAR handler not found.");
    var setVar = method.CreateDelegate<ScriptCmdHandler>();
    var target = new VarParam { Name = "$bulk", Value = "old" };
    var source = new CmdParam { Value = new string('x', 100_000) };
    CmdParam[] parameters = [target, source];
    bool originalVerbose = GlobalModules.VerboseDebugMode;
    try
    {
        GlobalModules.VerboseDebugMode = false;
        setVar(null!, parameters);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
            setVar(null!, parameters);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        if (target.Value != source.Value)
            throw new InvalidOperationException("SETVAR changed its assigned value.");
        if (allocated > 200_000)
            throw new InvalidOperationException($"Disabled SETVAR tracing allocated {allocated:N0} bytes.");
    }
    finally
    {
        GlobalModules.VerboseDebugMode = originalVerbose;
    }
}

static void SectorSaveAvoidsUniverseSnapshot()
{
    using var fixture = DatabaseFixture.Create(sectors: 20_000);
    ModDatabase database = fixture.Database;
    SectorData sector = database.GetSector(1234)
        ?? throw new InvalidOperationException("Test sector was not created.");
    sector.Warp[0] = 2345;
    database.SaveSector(sector);

    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 10; i++)
        database.SaveSector(sector);
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    if (allocated > 200_000)
        throw new InvalidOperationException($"Ten sector saves allocated {allocated:N0} bytes.");

    sector.Warp[0] = 3456;
    database.SaveSector(sector);
    if (database.GetSector(2345)?.WarpsIn.Contains(1234) != false ||
        database.GetSector(3456)?.WarpsIn.Contains(1234) != true)
        throw new InvalidOperationException("Sector save did not update reverse warps.");
}

static void PlanetLookupAvoidsRegistrySnapshot()
{
    using var fixture = DatabaseFixture.Create();
    ModDatabase database = fixture.Database;
    for (int i = 1; i <= 2_000; i++)
        database.SavePlanet(new Planet { Id = i, Name = $"Planet {i}", LastSector = i });

    database.GetPlanetsInSector(100);
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 20; i++)
    {
        List<Planet> planets = database.GetPlanetsInSector(100);
        if (planets.Count != 1 || planets[0].Id != 100)
            throw new InvalidOperationException("Sector planet lookup returned the wrong planet.");
    }
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    if (allocated > 200_000)
        throw new InvalidOperationException($"Twenty planet lookups allocated {allocated:N0} bytes.");
}

static void ReachableSectorBfsAvoidsPerSectorAllocations()
{
    using var fixture = DatabaseFixture.Create(sectors: 5_000);
    ModDatabase database = fixture.Database;
    for (int sector = 1; sector < 2_000; sector++)
        database.GetSector(sector)!.Warp[0] = sector + 1;

    database.GetSector(1)!.Warp[1] = 3;
    List<int> reachable = database.GetReachableSectorsBreadthFirst(1, new HashSet<int> { 2 });
    if (reachable.Count != 1_999 || reachable[0] != 1 || reachable[1] != 3 ||
        reachable[2] != 4 || reachable[^1] != 2_000)
        throw new InvalidOperationException("Reachable-sector BFS changed its order or avoid behavior.");

    database.GetReachableSectorsBreadthFirst(1);
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 10; i++)
        database.GetReachableSectorsBreadthFirst(1);
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    if (allocated > 800_000)
        throw new InvalidOperationException($"Ten reachable-sector traversals allocated {allocated:N0} bytes.");
}

static void ShortestPathAvoidsUniverseAllocations()
{
    using var fixture = DatabaseFixture.Create(sectors: 20_000);
    ModDatabase database = fixture.Database;
    for (int sector = 1; sector < 3_000; sector++)
        database.GetSector(sector)!.Warp[0] = sector + 1;
    database.GetSector(1)!.Warp[1] = 3;
    database.GetSector(2)!.Warp[1] = 4;
    database.GetSector(3)!.Warp[1] = 4;

    List<int> direct = database.CalculatePascalShortestPath(1, 4);
    if (!direct.SequenceEqual(new[] { 1, 2, 4 }))
        throw new InvalidOperationException("Shortest path changed stored warp order.");
    List<int> avoided = database.CalculatePascalShortestPath(1, 4, new HashSet<int> { 1, 2 });
    if (!avoided.SequenceEqual(new[] { 1, 3, 4 }))
        throw new InvalidOperationException("Shortest path changed avoid or start-sector semantics.");

    database.CalculatePascalShortestPath(1, 3_000);
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 50; i++)
        database.CalculatePascalShortestPath(1, 3_000);
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    if (allocated > 2_000_000)
        throw new InvalidOperationException($"Fifty shortest-path searches allocated {allocated:N0} bytes.");
}

static void StaticArrayLeavesAvoidEmptyLists()
{
    var root = new VarParam { Name = "$array" };
    root.SetArray(10_000);
    var field = typeof(VarParam).GetField("_vars", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    if (root.Vars.Count != 10_000 || field.GetValue(root.Vars[0]) != null)
        throw new InvalidOperationException("Static array leaves retained empty child lists.");
    if (root.GetIndexVar(new[] { "100" }).Name != "100")
        throw new InvalidOperationException("Static array indexing changed.");
    root.SetArray(10);
    if (root.VarCount != 10 || root.GetIndexVar(new[] { "10" }).Value != "0")
        throw new InvalidOperationException("Static array resize changed.");
    root.Dispose();
}

static void ScriptLabelLookupAvoidsRepeatedAllocations()
{
    string directory = Path.Combine(Path.GetTempPath(), "twx-label-cache-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "labels.ts");
    File.WriteAllText(path, ":entry\npause\n");
    using var interpreter = new ModInterpreter { ProgramDir = directory, ScriptDirectory = directory };
    var script = new Script(interpreter);
    try
    {
        script.GetFromFile(path, true);
        script.GotoLabel("entry");
        if (!script.LabelExists(":ENTRY"))
            throw new InvalidOperationException("Case-insensitive label lookup changed.");
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
            script.GotoLabel("entry");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated > 100_000)
            throw new InvalidOperationException($"Repeated label lookup allocated {allocated:N0} bytes.");
    }
    finally
    {
        script.Dispose();
        Directory.Delete(directory, true);
    }
}

static void LogDisabledIteration(int value)
{
    GlobalModules.DebugLog($"debug {value}");
    GlobalModules.TriggerDebugLog($"trigger {value}");
    GlobalModules.ScriptTraceDebugLog($"trace {value}");
    GlobalModules.VariablePersistenceDebugLog($"persistence {value}");
    GlobalModules.AutoRecorderDebugLog($"recorder {value}");
}

static void CommaFormattedTwxValuesAreNumeric()
{
    var integer = new CmdParam { Value = "1,000" };
    if (integer.DecValue != 1000d)
        throw new InvalidOperationException($"Expected 1,000 to coerce to 1000, got {integer.DecValue}.");

    var signedDecimal = new CmdParam { Value = "-2,943,163.5" };
    if (signedDecimal.DecValue != -2943163.5d)
    {
        throw new InvalidOperationException(
            $"Expected -2,943,163.5 to coerce to -2943163.5, got {signedDecimal.DecValue}.");
    }
}

static void NestedScriptLoadsPreserveConfiguredScriptRoot()
{
    string originalDirectory = Directory.GetCurrentDirectory();
    string directory = Path.Combine(Path.GetTempPath(), "twx-script-root-tests", Guid.NewGuid().ToString("N"));
    string botDirectory = Path.Combine(directory, "mombot");
    string moduleDirectory = Path.Combine(botDirectory, "Modes", "Resource");
    Directory.CreateDirectory(moduleDirectory);
    File.WriteAllText(Path.Combine(botDirectory, "mombot.ts"), "pause\n");
    File.WriteAllText(Path.Combine(moduleDirectory, "colo.ts"), "halt\n");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load("scripts/mombot/mombot.ts", silent: true);

        if (!string.Equals(interpreter.ScriptDirectory, directory, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Expected configured script root '{directory}', got '{interpreter.ScriptDirectory}'.");
        }

        string expected = Path.Combine(moduleDirectory, "colo.ts");
        string actual = interpreter.ResolveScriptPath("scripts/mombot/Modes/Resource/colo.ts");
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Expected nested module '{expected}', got '{actual}'.");
    }
    finally
    {
        Directory.SetCurrentDirectory(originalDirectory);
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void DelayTriggeredHaltRemovesScriptAndEmitsStopEvent()
{
    string directory = Path.Combine(Path.GetTempPath(), "twx-delay-stop-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "stopped.txt");
    string listenerPath = Path.Combine(directory, "listener.ts");
    string delayedPath = Path.Combine(directory, "delayed.ts");
    File.WriteAllText(listenerPath, $$"""
setvar $result_file "{{resultPath}}"
seteventtrigger stopped :stopped "SCRIPT STOPPED"
pause

:stopped
settextlinetrigger ready :ready "READY"
pause

:ready
write $result_file "stopped"
halt
""");
    File.WriteAllText(delayedPath, """
setdelaytrigger done :done 25
pause

:done
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load(listenerPath, silent: true);
        interpreter.Load(delayedPath, silent: true);

        DateTime deadline = DateTime.UtcNow.AddSeconds(2);
        while (interpreter.Count != 1 && DateTime.UtcNow < deadline)
            Thread.Sleep(10);

        if (interpreter.Count != 1)
            throw new InvalidOperationException($"Expected the delayed script to stop, found {interpreter.Count} scripts.");

        interpreter.DispatchCompleteLine("READY", "READY", forceTrigger: false);

        while (!File.Exists(resultPath) && DateTime.UtcNow < deadline)
            Thread.Sleep(10);

        if (!File.Exists(resultPath))
            throw new InvalidOperationException("Expected SCRIPT STOPPED listener to run after the delayed halt.");

        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected both scripts to be removed, found {interpreter.Count} running.");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void PromptProbeRearmsLineTriggerAfterPartialPromptHandler()
{
    string directory = Path.Combine(Path.GetTempPath(), "twx-prompt-probe-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "marker.txt");
    string scriptPath = Path.Combine(directory, "marker.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $result_file "{{resultPath}}"
settexttrigger prompt :prompt "Command prompt"
pause

:prompt
settextlinetrigger marker :marker #145&#8
pause

:marker
write $result_file "marker"
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load(scriptPath, silent: true);
        interpreter.DispatchPartialLine("Command prompt", "Command prompt", forceTrigger: false);
        interpreter.DispatchCompleteLine(
            "Command prompt \u0091\b/",
            "Command prompt \u0091\b/",
            forceTrigger: false);

        if (!File.Exists(resultPath))
            throw new InvalidOperationException("Expected the marker line trigger to fire after the partial prompt handler.");

        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected the marker script to stop, found {interpreter.Count} running.");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void PromptProbeFiresOnlyOncePerLine()
{
    string directory = Path.Combine(Path.GetTempPath(), "twx-prompt-probe-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "marker.txt");
    string scriptPath = Path.Combine(directory, "marker.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $result_file "{{resultPath}}"
settexttrigger prompt :first #145&#8
pause

:first
settexttrigger prompt :second #145&#8
pause

:second
write $result_file currentline
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load(scriptPath, silent: true);
        interpreter.DispatchPartialLine(
            "Planet command (?=help) [D] \u0091\b",
            "Planet command (?=help) [D] \u0091\b",
            forceTrigger: false);
        interpreter.DispatchCompleteLine(
            "Planet command (?=help) [D] \u0091\bC",
            "Planet command (?=help) [D] \u0091\bC",
            forceTrigger: false);

        if (File.Exists(resultPath))
            throw new InvalidOperationException("The rearmed probe matched the marker already consumed on the same line.");

        interpreter.DispatchCompleteLine(
            "Citadel command (?=help) \u0091\b",
            "Citadel command (?=help) \u0091\b",
            forceTrigger: false);

        if (!File.Exists(resultPath))
            throw new InvalidOperationException("Expected the rearmed probe to match the next prompt line.");

        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected the marker script to stop, found {interpreter.Count} running.");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void AutoRecorderRecordsWarpsAboveUInt16Range()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    var recorder = new AutoRecorder();
    recorder.RecordLine("Sector  : 54801 in uncharted space.");
    recorder.RecordLine("Warps to Sector(s) :  3634 - 17405 - 69793");

    SectorData sector = fixture.Database.GetSector(54801)
        ?? throw new InvalidOperationException("Expected sector 54801 to exist.");

    int[] warps = sector.Warp.Where(warp => warp > 0).ToArray();
    int[] expected = [3634, 17405, 69793];
    if (!warps.SequenceEqual(expected))
        throw new InvalidOperationException($"Expected warps [{string.Join(",", expected)}], got [{string.Join(",", warps)}].");
}

static void AutoRecorderLimpScanAvoidsFullUniverseSectorParameterWrites()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    SeedFriendlyLimpet(fixture.Database, 1200, 3);
    SeedFriendlyLimpet(fixture.Database, 1300, 7);
    fixture.Database.SetSectorVar(1200, "LIMPSEC", "1");
    fixture.Database.SetSectorVar(1300, "LIMPSEC", "1");

    long before = fixture.Database.ChangeStamp;

    var recorder = new AutoRecorder();
    recorder.RecordLine("Deployed  Limpet  Scan");
    recorder.RecordLine("  1200  3  Corp");
    recorder.RecordLine("3 Total");

    long delta = fixture.Database.ChangeStamp - before;
    if (delta > 4)
        throw new InvalidOperationException($"Expected limp scan reconciliation to touch only changed sectors, change stamp moved by {delta}.");

    if (fixture.Database.GetSectorVar(1200, "LIMPSEC") != "1")
        throw new InvalidOperationException("Expected scanned friendly limpet marker to remain.");

    string clearedMarker = fixture.Database.GetSectorVar(1300, "LIMPSEC");
    if (!string.IsNullOrEmpty(clearedMarker) && clearedMarker != "0")
        throw new InvalidOperationException($"Expected missing friendly limpet marker to be false, got '{clearedMarker}'.");

    SectorData cleared = fixture.Database.GetSector(1300)
        ?? throw new InvalidOperationException("Expected sector 1300 to exist.");
    if (cleared.MinesLimpet.Quantity != 0 || cleared.MinesLimpet.Owner.Length != 0)
        throw new InvalidOperationException("Expected missing friendly limpets to be cleared from sector data.");
}

static void AutoRecorderArmidScanAvoidsFullUniverseSectorParameterWrites()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    SeedFriendlyArmid(fixture.Database, 1200, 3);
    SeedFriendlyArmid(fixture.Database, 1300, 7);
    fixture.Database.SetSectorVar(1200, "MINESEC", "1");
    fixture.Database.SetSectorVar(1300, "MINESEC", "1");

    long before = fixture.Database.ChangeStamp;

    var recorder = new AutoRecorder();
    recorder.RecordLine("Deployed  Mine  Scan");
    recorder.RecordLine("  1200  3  Corp");
    recorder.RecordLine("3 Total");

    long delta = fixture.Database.ChangeStamp - before;
    if (delta > 4)
        throw new InvalidOperationException($"Expected armid scan reconciliation to touch only changed sectors, change stamp moved by {delta}.");

    if (fixture.Database.GetSectorVar(1200, "MINESEC") != "1")
        throw new InvalidOperationException("Expected scanned friendly armid marker to remain.");

    string clearedMarker = fixture.Database.GetSectorVar(1300, "MINESEC");
    if (!string.IsNullOrEmpty(clearedMarker) && clearedMarker != "0")
        throw new InvalidOperationException($"Expected missing friendly armid marker to be false, got '{clearedMarker}'.");

    SectorData cleared = fixture.Database.GetSector(1300)
        ?? throw new InvalidOperationException("Expected sector 1300 to exist.");
    if (cleared.MinesArmid.Quantity != 0 || cleared.MinesArmid.Owner.Length != 0)
        throw new InvalidOperationException("Expected missing friendly armids to be cleared from sector data.");
}

static void AutoRecorderFighterScanAvoidsFullUniverseSectorParameterWrites()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    SeedFriendlyFighter(fixture.Database, 1200, 3, FighterType.Defensive);
    SeedFriendlyFighter(fixture.Database, 1300, 7, FighterType.Toll);
    fixture.Database.SetSectorVar(1200, "FIGSEC", "1");
    fixture.Database.SetSectorVar(1300, "FIGSEC", "1");
    fixture.Database.SetSectorVar(2, "FIG_COUNT", "2");

    long before = fixture.Database.ChangeStamp;

    var recorder = new AutoRecorder();
    recorder.RecordLine("Deployed  Fighter  Scan");
    recorder.RecordLine("  1200  3  Corp  Defensive");
    recorder.RecordLine("3 Total");

    long delta = fixture.Database.ChangeStamp - before;
    if (delta > 4)
        throw new InvalidOperationException($"Expected fighter scan reconciliation to touch only changed sectors, change stamp moved by {delta}.");

    if (fixture.Database.GetSectorVar(1200, "FIGSEC") != "1")
        throw new InvalidOperationException("Expected scanned friendly fighter marker to remain.");

    string clearedMarker = fixture.Database.GetSectorVar(1300, "FIGSEC");
    if (!string.IsNullOrEmpty(clearedMarker) && clearedMarker != "0")
        throw new InvalidOperationException($"Expected missing friendly fighter marker to be false, got '{clearedMarker}'.");

    if (fixture.Database.GetSectorVar(2, "FIG_COUNT") != "1")
        throw new InvalidOperationException($"Expected FIG_COUNT=1, got '{fixture.Database.GetSectorVar(2, "FIG_COUNT")}'.");

    SectorData cleared = fixture.Database.GetSector(1300)
        ?? throw new InvalidOperationException("Expected sector 1300 to exist.");
    if (cleared.Fighters.Quantity != 0 ||
        cleared.Fighters.Owner.Length != 0 ||
        cleared.Fighters.FigType != FighterType.None)
    {
        throw new InvalidOperationException("Expected missing friendly fighters to be cleared from sector data.");
    }
}

static void AutoRecorderScanShorthandStoresExpandedCounts()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    SeedFriendlyFighter(fixture.Database, 1200, 125000, FighterType.Defensive);
    SeedFriendlyFighter(fixture.Database, 1300, 750000, FighterType.Defensive);

    var recorder = new AutoRecorder();
    recorder.RecordLine("Deployed  Fighter  Scan");
    recorder.RecordLine("  1200  250T  Corp  Defensive");
    recorder.RecordLine("  1300  1M  Corp  Defensive");
    recorder.RecordLine("1.25M Total");

    AssertFighterCount(fixture.Database, 1200, 250000);
    AssertFighterCount(fixture.Database, 1300, 1000000);

    recorder.RecordLine("Deployed  Mine  Scan");
    recorder.RecordLine("  2200  250T  Corp");
    recorder.RecordLine("  2300  1M  Corp");
    recorder.RecordLine("1.25M Total");

    AssertMineCount(fixture.Database, 2200, true, 250000);
    AssertMineCount(fixture.Database, 2300, true, 1000000);

    recorder.RecordLine("Deployed  Limpet  Scan");
    recorder.RecordLine("  3200  250T  Corp");
    recorder.RecordLine("250T Total");

    AssertMineCount(fixture.Database, 3200, false, 250000);
}

static void AutoRecorderCorporatePlanetScanReconcilesPlanetLocations()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);
    using var game = new GameInstance("corp-owner-test", "127.0.0.1", 0, 0);
    game.SeedShipStatus(new ShipStatus { Corp = 2, TraderName = "R Madam" });
    using var activeGame = new ActiveGameInstanceScope(game);

    fixture.Database.SavePlanet(new Planet
    {
        Id = 688,
        Name = ".",
        LastSector = 999,
        Owner = "belong to your Corp",
        Level = 5,
        Fighters = 1,
        FuelOre = 1,
        Organics = 1,
        Equipment = 1
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = 999,
        Name = "Stale Corporate",
        LastSector = 1234,
        Owner = "belong to your Corp",
        Level = 6
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = 1001,
        Name = "Bracket Corp",
        LastSector = 2468,
        Owner = "[2]",
        Level = 6
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = 1002,
        Name = "Other Corp",
        LastSector = 1357,
        Owner = "[3]",
        Level = 6
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = 1000,
        Name = "Personal",
        LastSector = 4321,
        Owner = "yours",
        Level = 3
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = -42,
        Name = ".",
        LastSector = 46,
        ObservedOrder = 2,
        Owner = "belong to your Corp",
        Shielded = true
    });

    var recorder = new AutoRecorder();
    recorder.RecordLine("                           Corporate Planet Scan                              ");
    recorder.RecordLine(" Sector  Planet Name    Ore  Org  Equ   Ore   Org   Equ   Fighters    Citadel");
    recorder.RecordLine(" Shields Population    -=Productions=-  -=-=-=-=-On Hands-=-=-=-=-    Credits");
    recorder.RecordLine("==============================================================================");
    recorder.RecordLine("    46   #688  .                        Class E, Striking Distanc     Level 6");
    recorder.RecordLine("   200   (12M)          12T    0    0  925T     0     0        20T          0");
    recorder.RecordLine("  6457   #1126 Tilting At Windmills     Class E, Striking Distanc  No Citadel");
    recorder.RecordLine("   ---   (0)              0    0    0   25T     0     0          0        ---");
    recorder.RecordLine("======   ============  ==== ==== ==== ===== ===== ===== ========== ==========");
    recorder.RecordLine("  206T   (129B)         44M  52M  31M  354M  200M  137M       112M         6B");

    Planet planet688 = fixture.Database.GetPlanet(688)
        ?? throw new InvalidOperationException("Expected corporate scan to keep planet 688.");
    if (planet688.LastSector != 46 ||
        planet688.Level != 6 ||
        planet688.Shielded != true ||
        planet688.Fighters != 20000 ||
        planet688.FuelOre != 925000 ||
        planet688.Organics != 0 ||
        planet688.Equipment != 0)
    {
        throw new InvalidOperationException(
            $"Expected planet 688 to update from TL scan, got sector={planet688.LastSector} level={planet688.Level} shielded={planet688.Shielded} fighters={planet688.Fighters} ore={planet688.FuelOre} org={planet688.Organics} equ={planet688.Equipment}.");
    }

    Planet planet1126 = fixture.Database.GetPlanet(1126)
        ?? throw new InvalidOperationException("Expected corporate scan to add planet 1126.");
    if (planet1126.LastSector != 6457 ||
        planet1126.Name != "Tilting At Windmills" ||
        planet1126.Level != 0 ||
        planet1126.Shielded != false ||
        planet1126.Fighters != 0)
    {
        throw new InvalidOperationException(
            $"Expected planet 1126 to update from TL scan, got sector={planet1126.LastSector} name='{planet1126.Name}' level={planet1126.Level} shielded={planet1126.Shielded} fighters={planet1126.Fighters}.");
    }

    Planet staleCorporate = fixture.Database.GetPlanet(999)
        ?? throw new InvalidOperationException("Expected stale corporate planet record to remain.");
    if (staleCorporate.LastSector != 0)
        throw new InvalidOperationException($"Expected stale corporate planet sector to clear, got {staleCorporate.LastSector}.");

    Planet bracketCorporate = fixture.Database.GetPlanet(1001)
        ?? throw new InvalidOperationException("Expected current-corp bracket planet record to remain.");
    if (bracketCorporate.LastSector != 0)
        throw new InvalidOperationException($"Expected stale [2] corporate planet sector to clear, got {bracketCorporate.LastSector}.");

    Planet otherCorp = fixture.Database.GetPlanet(1002)
        ?? throw new InvalidOperationException("Expected other-corp bracket planet record to remain.");
    if (otherCorp.LastSector != 1357)
        throw new InvalidOperationException($"Expected [3] planet sector to remain, got {otherCorp.LastSector}.");

    Planet personal = fixture.Database.GetPlanet(1000)
        ?? throw new InvalidOperationException("Expected personal planet record to remain.");
    if (personal.LastSector != 4321)
        throw new InvalidOperationException($"Expected personal planet sector to remain, got {personal.LastSector}.");

    if (fixture.Database.GetPlanet(-42) != null)
        throw new InvalidOperationException("Expected stale provisional corporate planet sighting to be removed.");

    SectorData sector46 = fixture.Database.GetSector(46)
        ?? throw new InvalidOperationException("Expected sector 46 to exist.");
    if (sector46.PlanetNames.Count != 1)
        throw new InvalidOperationException($"Expected TL scan to replace sector 46 planet sightings with one planet, got {sector46.PlanetNames.Count}.");

    long afterFirstScan = fixture.Database.ChangeStamp;
    recorder.RecordLine("Corporate Planet Scan");
    recorder.RecordLine(" Sector  Planet Name    Ore  Org  Equ   Ore   Org   Equ   Fighters    Citadel");
    recorder.RecordLine("==============================================================================");
    recorder.RecordLine("    46   #688  .                        Class E, Striking Distanc     Level 6");
    recorder.RecordLine("   200   (12M)          12T    0    0  925T     0     0        20T          0");
    recorder.RecordLine("  6457   #1126 Tilting At Windmills     Class E, Striking Distanc  No Citadel");
    recorder.RecordLine("   ---   (0)              0    0    0   25T     0     0          0        ---");
    recorder.RecordLine("======   ============  ==== ==== ==== ===== ===== ===== ========== ==========");

    if (fixture.Database.ChangeStamp != afterFirstScan)
        throw new InvalidOperationException("Expected identical corporate planet scan to avoid database churn.");
}

static void AutoRecorderPersonalPlanetScanReconcilesPlanetLocations()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);
    using var game = new GameInstance("personal-owner-test", "127.0.0.1", 0, 0);
    game.SeedShipStatus(new ShipStatus { Corp = 2, TraderName = "R Madam" });
    using var activeGame = new ActiveGameInstanceScope(game);

    fixture.Database.SavePlanet(new Planet
    {
        Id = 354,
        Name = "Old Personal",
        LastSector = 999,
        Owner = "yours",
        Level = 1
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = 777,
        Name = "Stale Personal",
        LastSector = 1234,
        Owner = "R Madam",
        Level = 5
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = 888,
        Name = "Corp Planet",
        LastSector = 4321,
        Owner = "belong to your Corp",
        Level = 6
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = -101,
        Name = ".",
        LastSector = 10266,
        ObservedOrder = 2,
        Owner = "yours",
        Shielded = true
    });
    fixture.Database.SavePlanet(new Planet
    {
        Id = -102,
        Name = ".",
        LastSector = 10266,
        ObservedOrder = 3,
        Owner = "Ferrengi [inferred]",
        Shielded = true
    });

    var recorder = new AutoRecorder();
    recorder.RecordLine("                           Personal Planet Scan                              ");
    recorder.RecordLine(" Sector  Planet Name    Ore  Org  Equ   Ore   Org   Equ   Fighters    Citadel");
    recorder.RecordLine(" Shields Population    -=Productions=-  -=-=-=-=-On Hands-=-=-=-=-    Credits");
    recorder.RecordLine("==============================================================================");
    recorder.RecordLine(" 10266   #354  M()M Pimp 44704          Class M, Final Frontier    No Citadel");
    recorder.RecordLine("   ---   (0)              0    0    0    1T     0     0          0          0");
    recorder.RecordLine(" 10266   #454  M()M Pimp 82875          Class E, Striking Distanc     Level 2");
    recorder.RecordLine("   ---   (0)              0    0    0   35T     0     0        18T          0");
    recorder.RecordLine("======   ============  ==== ==== ==== ===== ===== ===== ========== ==========");

    Planet planet354 = fixture.Database.GetPlanet(354)
        ?? throw new InvalidOperationException("Expected personal scan to keep planet 354.");
    if (planet354.LastSector != 10266 ||
        planet354.Owner != "yours" ||
        planet354.Level != 0 ||
        planet354.FuelOre != 1000 ||
        planet354.Fighters != 0)
    {
        throw new InvalidOperationException(
            $"Expected planet 354 to update from CY scan, got sector={planet354.LastSector} owner='{planet354.Owner}' level={planet354.Level} ore={planet354.FuelOre} fighters={planet354.Fighters}.");
    }

    Planet planet454 = fixture.Database.GetPlanet(454)
        ?? throw new InvalidOperationException("Expected personal scan to add planet 454.");
    if (planet454.LastSector != 10266 ||
        planet454.Owner != "yours" ||
        planet454.Level != 2 ||
        planet454.Fighters != 18000)
    {
        throw new InvalidOperationException(
            $"Expected planet 454 to update from CY scan, got sector={planet454.LastSector} owner='{planet454.Owner}' level={planet454.Level} fighters={planet454.Fighters}.");
    }

    Planet stalePersonal = fixture.Database.GetPlanet(777)
        ?? throw new InvalidOperationException("Expected stale personal planet record to remain.");
    if (stalePersonal.LastSector != 0)
        throw new InvalidOperationException($"Expected stale personal planet sector to clear, got {stalePersonal.LastSector}.");

    Planet corpPlanet = fixture.Database.GetPlanet(888)
        ?? throw new InvalidOperationException("Expected corp planet record to remain.");
    if (corpPlanet.LastSector != 4321)
        throw new InvalidOperationException($"Expected corp planet sector to remain after CY, got {corpPlanet.LastSector}.");

    if (fixture.Database.GetPlanet(-101) != null)
        throw new InvalidOperationException("Expected stale provisional personal planet sighting to be removed.");

    Planet otherProvisional = fixture.Database.GetPlanet(-102)
        ?? throw new InvalidOperationException("Expected non-personal provisional planet sighting to remain.");
    if (otherProvisional.LastSector != 10266)
        throw new InvalidOperationException($"Expected non-personal provisional sector to remain, got {otherProvisional.LastSector}.");
}

static void AutoRecorderRecordsPlanetConstructionStatus()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    var recorder = new AutoRecorder();
    recorder.RecordLine("Planet #1671 in sector 29929: .");
    recorder.RecordLine("Planet has a level 5 Citadel, treasury contains 0 credits.");
    recorder.RecordLine("Planetary Interdictor Generator under construction, 1 day(s) till complete.");

    Planet planet = fixture.Database.GetPlanet(1671)
        ?? throw new InvalidOperationException("Expected planet 1671 to be recorded.");
    if (!planet.ConstructionStatusKnown ||
        planet.ConstructionType != "Planetary Interdictor Generator" ||
        planet.ConstructionDaysRemaining != 1)
    {
        throw new InvalidOperationException(
            $"Expected PIG construction to persist in memory, got known={planet.ConstructionStatusKnown} type='{planet.ConstructionType}' days={planet.ConstructionDaysRemaining}.");
    }

    recorder.RecordLine("Thanks to the miracles of modern technology, your");
    recorder.RecordLine("Planetary Defense Shielding will be completed in 2 days!");

    planet = fixture.Database.GetPlanet(1671)
        ?? throw new InvalidOperationException("Expected planet 1671 to remain recorded.");
    if (!planet.ConstructionStatusKnown ||
        planet.ConstructionType != "Planetary Defense Shielding" ||
        planet.ConstructionDaysRemaining != 2)
    {
        throw new InvalidOperationException(
            $"Expected wrapped construction confirmation to update the planet, got known={planet.ConstructionStatusKnown} type='{planet.ConstructionType}' days={planet.ConstructionDaysRemaining}.");
    }

    fixture.Database.SaveDatabase();

    using var reopened = new ModDatabase();
    reopened.OpenDatabase(fixture.DatabasePath);
    Planet saved = reopened.GetPlanet(1671)
        ?? throw new InvalidOperationException("Expected planet 1671 after reopening the XDB.");
    if (!saved.ConstructionStatusKnown ||
        saved.ConstructionType != "Planetary Defense Shielding" ||
        saved.ConstructionDaysRemaining != 2)
    {
        throw new InvalidOperationException(
            $"Expected construction status to survive XDB reload, got known={saved.ConstructionStatusKnown} type='{saved.ConstructionType}' days={saved.ConstructionDaysRemaining}.");
    }
}

static void AutoRecorderRecordsAndPersistsPlanetColonists()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    var recorder = new AutoRecorder();
    recorder.RecordLine("Planet #6310 in sector 18003: Zippity Doo Dah");
    recorder.RecordLine("Fuel Ore     599,975          1    599,975  7,425,155          0  7,500,000");
    recorder.RecordLine("Organics     120,032          1    120,032  1,363,000          0  2,000,000");
    recorder.RecordLine("Equipment    273,027          1    273,027  5,853,000          0  2,000,000");

    Planet planet = fixture.Database.GetPlanet(6310)
        ?? throw new InvalidOperationException("Expected planet 6310 to be recorded.");
    if (planet.FuelColonists != 599975 ||
        planet.OrganicsColonists != 120032 ||
        planet.EquipmentColonists != 273027 ||
        planet.FuelOre != 7425155 ||
        planet.Organics != 1363000 ||
        planet.Equipment != 5853000)
    {
        throw new InvalidOperationException(
            $"Expected planet inventory and colonists to be recorded, got fuel={planet.FuelOre}/{planet.FuelColonists} org={planet.Organics}/{planet.OrganicsColonists} equ={planet.Equipment}/{planet.EquipmentColonists}.");
    }

    fixture.Database.SaveDatabase();

    using var reopened = new ModDatabase();
    reopened.OpenDatabase(fixture.DatabasePath);
    Planet saved = reopened.GetPlanet(6310)
        ?? throw new InvalidOperationException("Expected planet 6310 after reopening the XDB.");
    if (saved.FuelColonists != 599975 ||
        saved.OrganicsColonists != 120032 ||
        saved.EquipmentColonists != 273027)
    {
        throw new InvalidOperationException(
            $"Expected planet colonists to survive XDB reload, got fuel={saved.FuelColonists} org={saved.OrganicsColonists} equ={saved.EquipmentColonists}.");
    }
}

static void AssertFighterCount(ModDatabase database, int sectorNumber, int expected)
{
    SectorData sector = database.GetSector(sectorNumber)
        ?? throw new InvalidOperationException($"Sector {sectorNumber} was not created.");

    if (sector.Fighters.Quantity != expected)
        throw new InvalidOperationException($"Expected sector {sectorNumber} fighters={expected}, got {sector.Fighters.Quantity}.");
}

static void AssertMineCount(ModDatabase database, int sectorNumber, bool armid, int expected)
{
    SectorData sector = database.GetSector(sectorNumber)
        ?? throw new InvalidOperationException($"Sector {sectorNumber} was not created.");

    int actual = armid ? sector.MinesArmid.Quantity : sector.MinesLimpet.Quantity;
    if (actual != expected)
        throw new InvalidOperationException($"Expected sector {sectorNumber} {(armid ? "armids" : "limpets")}={expected}, got {actual}.");
}

static void GetSectorRefreshesFlatWarpArrayFields()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    SeedWarps(fixture.Database, 58762, 4973, 32721, 48980, 54878, 69014, 70319);
    SeedWarps(fixture.Database, 69014, 16736, 17193, 30493, 58762, 62690, 71958);

    string directory = Path.Combine(Path.GetTempPath(), "twx-getsector-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "getsector.txt");
    string scriptPath = Path.Combine(directory, "getsector.ts");
    File.WriteAllText(scriptPath, $$"""
getsector 58762 $sector
write "{{resultPath}}" $sector.warps
write "{{resultPath}}" $sector.warp[1]
setvar $i 1
write "{{resultPath}}" $sector.warp[$i]
getsector 69014 $sector
write "{{resultPath}}" $sector.warps
write "{{resultPath}}" $sector.warp[1]
write "{{resultPath}}" $sector.warp[$i]
write "{{resultPath}}" sector.warps[69014][1]
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };
        ScriptRef.SetActiveDatabase(interpreter.RuntimeContext, fixture.Database);

        interpreter.Load(scriptPath, silent: true);

        string[] actual = File.Exists(resultPath)
            ? File.ReadAllLines(resultPath)
            : Array.Empty<string>();
        string[] expected =
        [
            "6",
            "4973",
            "4973",
            "6",
            "16736",
            "16736",
            "16736",
        ];

        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException($"Expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}].");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void GetSectorRefreshesNamespacedSelfTargetWarpFields()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    SeedWarps(fixture.Database, 58762, 4973, 32721, 48980, 54878, 69014, 70319);
    SeedWarps(fixture.Database, 69014, 16736, 17193, 30493, 58762, 62690, 71958);

    string directory = Path.Combine(Path.GetTempPath(), "twx-getsector-self-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "getsector-self.txt");
    string scriptPath = Path.Combine(directory, "getsector-self.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $move~cursector 58762
getsector $move~cursector $move~cursector
setvar $i 1
write "{{resultPath}}" $move~cursector.warp[$i]
setvar $move~cursector 69014
getsector $move~cursector $move~cursector
write "{{resultPath}}" $move~cursector.warp[$i]
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };
        ScriptRef.SetActiveDatabase(interpreter.RuntimeContext, fixture.Database);

        interpreter.Load(scriptPath, silent: true);

        string[] actual = File.Exists(resultPath)
            ? File.ReadAllLines(resultPath)
            : Array.Empty<string>();
        string[] expected =
        [
            "4973",
            "16736",
        ];

        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException($"Expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}].");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void GetSectorNamespacedRecordWarpFieldsStayStable()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    SeedWarps(fixture.Database, 16069, 29459, 34358, 49110);
    SeedWarps(fixture.Database, 29459, 16069, 16173, 18786, 32651, 34792, 41647);

    string directory = Path.Combine(Path.GetTempPath(), "twx-getsector-record-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "getsector-record.txt");
    string scriptPath = Path.Combine(directory, "getsector-record.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $portcheck~sector 16069
setvar $portcheck~i 1
getsector $portcheck~sector $portcheck~sectorinfo
write "{{resultPath}}" $portcheck~sectorinfo.warps
write "{{resultPath}}" $portcheck~sectorinfo.warp[$portcheck~i]
setvar $portcheck~sector 29459
setvar $portcheck~i 6
getsector $portcheck~sector $portcheck~sectorinfo
write "{{resultPath}}" $portcheck~sectorinfo.warps
write "{{resultPath}}" $portcheck~sectorinfo.warp[$portcheck~i]
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };
        ScriptRef.SetActiveDatabase(interpreter.RuntimeContext, fixture.Database);

        interpreter.Load(scriptPath, silent: true);

        string[] actual = File.Exists(resultPath)
            ? File.ReadAllLines(resultPath)
            : Array.Empty<string>();
        string[] expected =
        [
            "3",
            "29459",
            "6",
            "41647",
        ];

        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException($"Expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}].");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void SectorWarpsUsesCurrentDynamicIndexAfterGetSector()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create(sectors: 100000);

    SeedWarps(fixture.Database, 58762, 4973, 32721, 48980, 54878, 69014, 70319);
    SeedWarps(fixture.Database, 4043, 6967, 14343, 17193, 48876, 50947, 72677);
    SeedWarps(fixture.Database, 70319, 4164, 9028, 12229, 12389, 49884, 58762);

    string directory = Path.Combine(Path.GetTempPath(), "twx-sector-warps-dynamic-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "sector-warps-dynamic.txt");
    string scriptPath = Path.Combine(directory, "sector-warps-dynamic.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $move~cursector 58762
setvar $move~i 6
getsector $move~cursector $move~cursector
setvar $candidate sector.warps[$move~cursector][$move~i]
write "{{resultPath}}" $candidate
setvar $move~cursector 4043
setvar $move~i 5
getsector $move~cursector $move~cursector
setvar $candidate sector.warps[$move~cursector][$move~i]
write "{{resultPath}}" $candidate
setvar $move~cursector 70319
setvar $move~i 1
getsector $move~cursector $move~cursector
setvar $candidate sector.warps[$move~cursector][$move~i]
write "{{resultPath}}" $candidate
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };
        ScriptRef.SetActiveDatabase(interpreter.RuntimeContext, fixture.Database);

        interpreter.Load(scriptPath, silent: true);

        string[] actual = File.Exists(resultPath)
            ? File.ReadAllLines(resultPath)
            : Array.Empty<string>();
        string[] expected =
        [
            "70319",
            "50947",
            "4164",
        ];

        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException($"Expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}].");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void SeedWarps(ModDatabase database, int sectorNumber, params int[] warps)
{
    SectorData sector = database.GetSector(sectorNumber)
        ?? throw new InvalidOperationException($"Sector {sectorNumber} was not created.");

    Array.Clear(sector.Warp);
    for (int i = 0; i < warps.Length && i < sector.Warp.Length; i++)
        sector.Warp[i] = warps[i];
    database.SaveSector(sector);
}

static void StaleDatabaseHandleCannotOverwriteResetDatabase()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    string directory = Path.Combine(Path.GetTempPath(), "twx-core-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string dbPath = Path.Combine(directory, "game.xdb");

    try
    {
        var stale = new ModDatabase();
        stale.CreateDatabase(dbPath, new DataHeader { Sectors = 100000, CommandChar = '$' });

        SectorData staleSector = stale.GetSector(54801)
            ?? throw new InvalidOperationException("Expected stale sector to exist.");
        staleSector.Warp[0] = 3634;
        staleSector.Warp[1] = 17405;
        staleSector.Warp[2] = 69793;
        stale.SaveSector(staleSector);
        stale.SaveDatabase();

        var reset = new ModDatabase();
        reset.CreateDatabase(dbPath, new DataHeader { Sectors = 100000, CommandChar = '$' });
        reset.CloseDatabase();

        stale.CloseDatabase();

        var fresh = new ModDatabase();
        fresh.OpenDatabase(dbPath);
        SectorData freshSector = fresh.GetSector(54801)
            ?? throw new InvalidOperationException("Expected fresh sector to exist.");
        int[] warps = freshSector.Warp.Where(warp => warp > 0).ToArray();
        fresh.CloseDatabase();

        if (warps.Length != 0)
            throw new InvalidOperationException($"Expected reset sector to have no warps, got [{string.Join(",", warps)}].");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void DistinctPromptProbesFireOnOneLine()
{
    string directory = Path.Combine(Path.GetTempPath(), "twx-prompt-probe-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "marker.txt");
    string scriptPath = Path.Combine(directory, "marker.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $result_file "{{resultPath}}"
settexttrigger prompt :first #145&#8
pause

:first
settexttrigger prompt :second #145&#8
pause

:second
write $result_file currentline
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load(scriptPath, silent: true);
        interpreter.DispatchPartialLine(
            "Planet command (?=help) [D] \u0091\b",
            "Planet command (?=help) [D] \u0091\b",
            forceTrigger: false);
        interpreter.DispatchPartialLine(
            "Planet command (?=help) [D] \u0091\b\u0091\b",
            "Planet command (?=help) [D] \u0091\b\u0091\b",
            forceTrigger: false);

        if (!File.Exists(resultPath))
            throw new InvalidOperationException("Expected the second distinct probe to fire on the same partial line.");

        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected the marker script to stop, found {interpreter.Count} running.");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void SetSTriggerOnlyFiresAtTextStart()
{
    string directory = Path.Combine(Path.GetTempPath(), "twx-start-trigger-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "marker.txt");
    string scriptPath = Path.Combine(directory, "start-trigger.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $result_file "{{resultPath}}"
setstrigger prompt :prompt "READY"
pause

:prompt
write $result_file currentline
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load(scriptPath, silent: true);
        interpreter.DispatchCompleteLine("NOT READY", "NOT READY", forceTrigger: false);

        if (File.Exists(resultPath))
            throw new InvalidOperationException("SETSTRIGGER matched text that was not at the start.");

        interpreter.DispatchPartialLine("READY prompt", "READY prompt", forceTrigger: false);

        if (!File.Exists(resultPath))
            throw new InvalidOperationException("Expected SETSTRIGGER to match text at the start.");

        string currentLine = File.ReadAllText(resultPath).TrimEnd('\r', '\n');
        if (currentLine != "READY prompt")
            throw new InvalidOperationException($"Expected currentline from matching text, got '{currentLine}'.");

        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected the start trigger script to stop, found {interpreter.Count} running.");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void SetSLineTriggerOnlyFiresAtLineStart()
{
    string directory = Path.Combine(Path.GetTempPath(), "twx-start-line-trigger-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "marker.txt");
    string scriptPath = Path.Combine(directory, "start-line-trigger.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $result_file "{{resultPath}}"
setslinetrigger marker :marker "READY"
pause

:marker
write $result_file currentline
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load(scriptPath, silent: true);
        interpreter.DispatchPartialLine("READY partial", "READY partial", forceTrigger: false);

        if (File.Exists(resultPath))
            throw new InvalidOperationException("SETSLINETRIGGER fired on a partial line.");

        interpreter.DispatchCompleteLine("NOT READY", "NOT READY", forceTrigger: false);

        if (File.Exists(resultPath))
            throw new InvalidOperationException("SETSLINETRIGGER matched text that was not at the start.");

        interpreter.DispatchCompleteLine("READY line", "READY line", forceTrigger: false);

        if (!File.Exists(resultPath))
            throw new InvalidOperationException("Expected SETSLINETRIGGER to match text at the start of a complete line.");

        string currentLine = File.ReadAllText(resultPath).TrimEnd('\r', '\n');
        if (currentLine != "READY line")
            throw new InvalidOperationException($"Expected currentline from matching line, got '{currentLine}'.");

        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected the start line trigger script to stop, found {interpreter.Count} running.");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void SectorParameterScansCanRunHighVolumeLocalWork()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    using var fixture = DatabaseFixture.Create();
    string directory = Path.Combine(Path.GetTempPath(), "twx-sector-parameter-loop-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "complete.txt");
    string scriptPath = Path.Combine(directory, "sector-parameter-scan.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $i 1
while ($i <= sectors)
    setvar $repeat 1
    while ($repeat <= 100)
        setvar $scratch $i
        add $repeat 1
    end
    setsectorparameter $i "FIGSEC" false
    add $i 1
end
write "{{resultPath}}" "complete"
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };
        ScriptRef.SetActiveDatabase(interpreter.RuntimeContext, fixture.Database);

        interpreter.Load(scriptPath, silent: true);

        if (!File.Exists(resultPath))
            throw new InvalidOperationException("Expected the long sector parameter scan to complete.");
        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected the scan script to stop, found {interpreter.Count} running.");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void HighVolumeLocalLoopsCanComplete()
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    string directory = Path.Combine(Path.GetTempPath(), "twx-local-loop-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string resultPath = Path.Combine(directory, "complete.txt");
    string scriptPath = Path.Combine(directory, "local-loop.ts");
    File.WriteAllText(scriptPath, $$"""
setvar $i 0
while ($i < 2000000)
    add $i 1
end
write "{{resultPath}}" "complete"
halt
""");

    try
    {
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load(scriptPath, silent: true);

        if (!File.Exists(resultPath))
            throw new InvalidOperationException("Expected the high-volume local loop to complete.");
        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected the local loop script to stop, found {interpreter.Count} running.");
    }
    finally
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void TopLevelReturnTerminatesWithoutScriptError()
{
    string directory = Path.Combine(Path.GetTempPath(), "twx-top-level-return-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    string scriptPath = Path.Combine(directory, "top-level-return.ts");
    File.WriteAllText(scriptPath, "goto :done\n\n:done\nreturn\n");

    TextWriter originalOut = Console.Out;
    using var output = new StringWriter();
    try
    {
        Console.SetOut(output);
        using var interpreter = new ModInterpreter
        {
            ProgramDir = directory,
            ScriptDirectory = directory,
        };

        interpreter.Load(scriptPath, silent: true);

        if (interpreter.Count != 0)
            throw new InvalidOperationException($"Expected top-level return to stop the script, found {interpreter.Count} running.");
        if (output.ToString().Contains("Return without gosub", StringComparison.Ordinal))
            throw new InvalidOperationException("Top-level return emitted a script error.");
    }
    finally
    {
        Console.SetOut(originalOut);
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}

static void GameFileLockInspectionReportsStalePid()
{
    using var fixture = LockFixture.Create();
    GameFileLock.Info info = GameFileLock.TryInspect(fixture.LockFilePath)
        ?? throw new InvalidOperationException("Expected lock metadata to be readable.");

    if (info.Pid != int.MaxValue)
        throw new InvalidOperationException($"Expected stale PID {int.MaxValue}, got {info.Pid}.");

    if (info.IsProcessRunning)
        throw new InvalidOperationException("Expected fake PID to be reported as not running.");

    if (!string.Equals(Path.GetFullPath(fixture.ConfigPath), info.ConfigPath, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Expected configPath metadata to round-trip.");
}

static void GameFileLockStaleRemovalDeletesLock()
{
    using var fixture = LockFixture.Create();
    if (!GameFileLock.TryRemoveIfStale(fixture.LockFilePath))
        throw new InvalidOperationException("Expected stale lock deletion to return true.");

    if (File.Exists(fixture.LockFilePath))
        throw new InvalidOperationException("Expected stale lock file to be deleted.");
}

sealed class InterpolationProbe
{
    public int FormatCount { get; private set; }

    public override string ToString()
    {
        FormatCount++;
        return "probe";
    }
}

sealed class BlockingReadStream : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => 0;
    public override long Position
    {
        get => 0;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        Thread.Sleep(Timeout.Infinite);
        return 0;
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

sealed class DatabaseFixture : IDisposable
{
    private readonly string _directory;

    private DatabaseFixture(string directory, ModDatabase database)
    {
        _directory = directory;
        Database = database;
        DatabasePath = Path.Combine(directory, "game.xdb");
    }

    public ModDatabase Database { get; }
    public string DatabasePath { get; }

    public static DatabaseFixture Create(int sectors = 5000)
    {
        string directory = Path.Combine(Path.GetTempPath(), "twx-core-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var database = new ModDatabase();
        string databasePath = Path.Combine(directory, "game.xdb");
        database.CreateDatabase(databasePath, new DataHeader
        {
            Sectors = sectors,
            CommandChar = '$',
        });
        ScriptRef.SetActiveDatabase(database);

        return new DatabaseFixture(directory, database);
    }

    public void Dispose()
    {
        ScriptRef.SetActiveDatabase(null);
        try { Database.CloseDatabase(); } catch { }
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }
}

sealed class LockFixture : IDisposable
{
    private readonly string _directory;

    private LockFixture(string directory, string configPath, string lockFilePath)
    {
        _directory = directory;
        ConfigPath = configPath;
        LockFilePath = lockFilePath;
    }

    public string ConfigPath { get; }
    public string LockFilePath { get; }

    public static LockFixture Create()
    {
        string directory = Path.Combine(Path.GetTempPath(), "twx-core-lock-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string configPath = Path.Combine(directory, "game.json");
        string databasePath = Path.Combine(directory, "game.xdb");
        string lockFilePath = GameFileLock.GetLockFilePath(configPath);

        File.WriteAllText(configPath, "{}");
        File.WriteAllText(lockFilePath, """
{
  "owner": "test",
  "pid": 2147483647,
  "processName": "missing-process",
  "configPath": "__CONFIG__",
  "databasePath": "__DATABASE__",
  "acquiredUtc": "2026-08-08T00:00:00.0000000+00:00"
}
""".Replace("__CONFIG__", EscapeJson(configPath), StringComparison.Ordinal)
   .Replace("__DATABASE__", EscapeJson(databasePath), StringComparison.Ordinal));

        return new LockFixture(directory, configPath, lockFilePath);
    }

    private static string EscapeJson(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }
}

sealed class ActiveGameInstanceScope : IDisposable
{
    private readonly GameInstance? _previous;

    public ActiveGameInstanceScope(GameInstance game)
    {
        _previous = GlobalModules.CurrentContext.ActiveGameInstance;
        GlobalModules.CurrentContext.ActiveGameInstance = game;
    }

    public void Dispose()
    {
        GlobalModules.CurrentContext.ActiveGameInstance = _previous;
    }
}
