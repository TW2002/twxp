using System.Text;
using Avalonia.Threading;
using Core = TWXProxy.Core;

namespace MTC;

public partial class MainWindow
{
    private void ApplyJsonRpcPreferences(bool preferBoundTab = false)
    {
        foreach (MtcTabPrototype tab in _mtcTabs)
        {
            EmbeddedGameConfig? config = ReferenceEquals(tab, _boundMtcTab)
                ? _embeddedGameConfig : tab.EmbeddedGameConfig;
            string gameName = config?.Name ?? string.Empty;
            if (tab.JsonRpcEnabled && !string.Equals(tab.JsonRpcGameName, gameName, StringComparison.OrdinalIgnoreCase))
            {
                tab.JsonRpcEnabled = false;
                tab.JsonRpcServer?.Stop();
            }
            if (!tab.JsonRpcEnabled || !tab.IsLiveSession || Volatile.Read(ref tab.Closed) != 0 || config == null)
            {
                tab.JsonRpcServer?.Stop();
                continue;
            }

            try
            {
                config.Mtc ??= new EmbeddedMtcConfig();
                config.Mtc.JsonRpc ??= new EmbeddedMtcJsonRpcConfig();
                EmbeddedMtcJsonRpcConfig prefs = config.Mtc.JsonRpc;
                if (string.IsNullOrWhiteSpace(prefs.AuthToken))
                {
                    prefs.AuthToken = AppPreferences.GenerateJsonRpcAuthToken();
                    ExecuteInMtcTabSession(tab, RequestCurrentGameConfigSave);
                }
                tab.JsonRpcServer ??= new MtcJsonRpcServer(BuildMtcRpcBridge(tab));
                tab.JsonRpcServer.ApplyOptions(new MtcJsonRpcServerOptions
                {
                    Enabled = true,
                    BindAddress = AppPreferences.NormalizeJsonRpcBindAddress(prefs.BindAddress),
                    Port = AppPreferences.NormalizeJsonRpcPort(prefs.Port),
                    AuthToken = AppPreferences.NormalizeJsonRpcAuthToken(prefs.AuthToken),
                    ApprovalLevel = MtcRpcApprovalLevels.Parse(prefs.ApprovalLevel),
                });
                int listeningPort = tab.JsonRpcServer.ListeningPort;
                tab.JsonRpcLastError = string.Empty;
                if (listeningPort > 0 && listeningPort != prefs.Port)
                {
                    prefs.Port = listeningPort;
                    ExecuteInMtcTabSession(tab, RequestCurrentGameConfigSave);
                }
            }
            catch (Exception ex)
            {
                tab.JsonRpcEnabled = false;
                tab.JsonRpcServer?.Stop();
                tab.JsonRpcLastError = ex.Message;
                Core.GlobalModules.DebugLog($"[MTC.JsonRpc] failed to start for {gameName}: {ex}\n");
            }
        }
    }

    private EmbeddedMtcJsonRpcConfig GetCurrentJsonRpcConfig()
    {
        if (_embeddedGameConfig == null)
            return new EmbeddedMtcJsonRpcConfig();

        _embeddedGameConfig.Mtc ??= new EmbeddedMtcConfig();
        _embeddedGameConfig.Mtc.JsonRpc ??= new EmbeddedMtcJsonRpcConfig();
        return _embeddedGameConfig.Mtc.JsonRpc;
    }

    private MtcRpcBridge BuildMtcRpcBridge(MtcTabPrototype owner)
    {
        Task<T> InOwner<T>(Func<Task<T>> action)
            => ExecuteInOptionalMtcTabSessionAsync(owner, () =>
            {
                if (Volatile.Read(ref owner.Closed) != 0 || !owner.JsonRpcEnabled)
                    throw new MtcRpcException(-32005, "This proxy session is no longer available.");
                return action();
            });
        bool IsOwnGame(string? gameName)
            => string.IsNullOrWhiteSpace(gameName) ||
               string.Equals(gameName, GetMtcTabGameIdentity(owner), StringComparison.OrdinalIgnoreCase);

        return new MtcRpcBridge
        {
            GetContextAsync = count => InOwner(() => BuildMtcRpcContextAsync(count)),
            GetRecentEventsAsync = (limit, ansi) => InOwner(() => GetMtcRpcRecentEventsAsync(limit, ansi)),
            QuerySectorAsync = sector => InOwner(() => QueryMtcRpcSectorAsync(sector)),
            GetPortAsync = (name, sector) => InOwner(() => InvokeMtcRpcUiAsync(() => Task.FromResult(
                MtcRpcPortData.Read(_sessionDb, GetGameAgentGameName(), name, sector)))),
            UpdatePortAsync = request => InOwner(() => InvokeMtcRpcUiAsync(() =>
            {
                if (Volatile.Read(ref owner.Closed) != 0 || !owner.JsonRpcEnabled)
                    throw new MtcRpcException(-32005, "This proxy session is no longer available.");
                return Task.FromResult(MtcRpcPortData.Update(_sessionDb, GetGameAgentGameName(), request));
            })),
            ListScriptsAsync = () => InOwner(ListMtcRpcScriptsAsync),
            GetDebugSettingsAsync = name => InOwner(() =>
                IsOwnGame(name) ? GetMtcRpcDebugSettingsAsync(name) :
                throw new MtcRpcException(-32005, "The requested game belongs to another proxy session.")),
            SetDebugSettingsAsync = (name, patch) => InOwner(() =>
                IsOwnGame(name) ? SetMtcRpcDebugSettingsAsync(name, patch) :
                throw new MtcRpcException(-32005, "The requested game belongs to another proxy session.")),
            SendCommandAsync = (command, enter) => InOwner(() => SendMtcRpcCommandAsync(owner, command, enter)),
            SendPromptCommandAsync = request => InOwner(() => SendMtcRpcPromptCommandAsync(owner, request)),
            RunMombotCommandAsync = command => InOwner(() => ExecuteGameAgentMombotCommandAsync(command)),
            RunScriptAsync = script => InOwner(() => RunMtcRpcScriptAsync(script)),
            StopScriptAsync = (id, name) => InOwner(() => StopMtcRpcScriptAsync(id, name)),
            ApproveActionAsync = (action, details) => InOwner(() => ApproveMtcRpcActionAsync(action, details)),
        };
    }

    private Task<MtcRpcDebugSnapshot> GetMtcRpcDebugSettingsAsync(string? gameName)
        => InvokeMtcRpcDebugUiAsync(gameName, () => Task.FromResult(
            MtcRpcDebugSettings.Snapshot(GetMtcTabGameIdentity(ResolveCurrentMtcTabContext()!), GetCurrentDebugConfig())));

    private Task<MtcRpcDebugSnapshot> SetMtcRpcDebugSettingsAsync(string gameName, IReadOnlyDictionary<string, bool> patch)
        => InvokeMtcRpcDebugUiAsync(gameName, async () =>
        {
            if (_embeddedGameConfig == null)
                throw new MtcRpcException(-32005, "No game configuration is loaded for debug settings.");

            MtcRpcDebugSettings.Apply(GetCurrentDebugConfig(), patch);
            ApplyDebugLoggingPreferences(applyHaggleDebugLogging: false);
            MtcRpcDebugSettings.ApplyHagglePatch(patch,
                AppPaths.GetPortHaggleDebugLogPath(), AppPaths.GetPlanetHaggleDebugLogPath());
            await SaveCurrentDebugConfigAsync().ConfigureAwait(true);
            return MtcRpcDebugSettings.Snapshot(gameName, GetCurrentDebugConfig());
        });

    private Task<T> InvokeMtcRpcDebugUiAsync<T>(string? gameName, Func<Task<T>> action)
    {
        var callerTab = ResolveCurrentMtcTabContext();
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (callerTab == null || Volatile.Read(ref callerTab.Closed) != 0 || !callerTab.JsonRpcEnabled ||
                    string.IsNullOrWhiteSpace(GetMtcTabGameIdentity(callerTab)))
                    throw new MtcRpcException(-32005, "This proxy session is no longer available.");
                if (!string.IsNullOrWhiteSpace(gameName) &&
                    !string.Equals(gameName, GetMtcTabGameIdentity(callerTab), StringComparison.OrdinalIgnoreCase))
                    throw new MtcRpcException(-32005, "The requested game belongs to another proxy session.");
                completion.SetResult(await ExecuteInOptionalMtcTabSessionAsync(callerTab, action));
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task;
    }

    private Task<GameAgentContextSnapshot> BuildMtcRpcContextAsync(int recentEventCount)
        => InvokeMtcRpcUiAsync(() =>
        {
            // Prompt consumers must not wait for the throttled dashboard refresh.
            // Leave the pending update in place so its scheduled visual refresh runs.
            var owner = ResolveCurrentMtcTabContext();
            if (owner?.PendingShipStatus is { } pendingStatus)
                ApplyShipStatusToTabState(owner, pendingStatus, notifyChanged: false, observeAgent: false);
            _gameAgent.SetGameName(GetGameAgentGameName());
            return Task.FromResult(_gameAgent.BuildContextSnapshot(
                _state,
                _sessionDb,
                BuildGameAgentBotSnapshot(),
                BuildGameAgentOnlinePlayersSnapshot(),
                BuildGameAgentRunningScriptsSnapshot(),
                recentEventCount));
        });

    private Task<IReadOnlyList<GameAgentEvent>> GetMtcRpcRecentEventsAsync(int limit, bool includeAnsi)
    {
        IReadOnlyList<GameAgentEvent> events = _gameAgent.GetRecentEvents(limit);
        if (includeAnsi)
            return Task.FromResult(events);

        IReadOnlyList<GameAgentEvent> stripped = events
            .Select(evt => new GameAgentEvent
            {
                Timestamp = evt.Timestamp,
                GameName = evt.GameName,
                Kind = evt.Kind,
                PlainText = evt.PlainText,
                AnsiText = string.Empty,
                CurrentSector = evt.CurrentSector,
                PromptSurface = evt.PromptSurface,
                Metadata = evt.Metadata,
            })
            .ToArray();
        return Task.FromResult(stripped);
    }

    private Task<GameAgentSectorSnapshot?> QueryMtcRpcSectorAsync(int sector)
        => InvokeMtcRpcUiAsync(() => Task.FromResult(GameAgentRuntime.BuildSectorSnapshot(_sessionDb, sector)));

    private async Task<IReadOnlyList<GameAgentRunningScriptSnapshot>> ListMtcRpcScriptsAsync()
    {
        GameAgentContextSnapshot context = await BuildMtcRpcContextAsync(recentEventCount: 0).ConfigureAwait(false);
        return context.RunningScripts;
    }

    private Task<MtcRpcActionResult> SendMtcRpcCommandAsync(MtcTabPrototype owner, string command, bool appendEnter)
        => ExecuteInOptionalMtcTabSessionAsync(owner, () =>
        {
            if (Volatile.Read(ref owner.Closed) != 0 || !IsMtcRpcConnected())
                return Task.FromResult(MtcRpcActionResult.Fail("No active game connection."));

            string payload = command ?? string.Empty;
            if (appendEnter && !payload.EndsWith('\r') && !payload.EndsWith('\n'))
                payload += "\r";

            byte[] bytes = Encoding.Latin1.GetBytes(payload);
            // The visible terminal stays bound to the selected tab during background-tab RPC.
            var sendInput = owner.TerminalInputHandler;
            if (sendInput == null)
                return Task.FromResult(MtcRpcActionResult.Fail("Terminal input is not available."));

            sendInput(bytes);
            return Task.FromResult(MtcRpcActionResult.Ok("Command submitted through the MTC terminal input path.", new Dictionary<string, string>
            {
                ["bytes"] = bytes.Length.ToString(),
                ["appendEnter"] = appendEnter ? "true" : "false",
            }));
        });

    private Task<MtcRpcActionResult> RunMtcRpcScriptAsync(string script)
        => InvokeMtcRpcUiAsync(() =>
        {
            string scriptReference = (script ?? string.Empty).Trim().Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(scriptReference))
                return Task.FromResult(MtcRpcActionResult.Fail("Script name is required."));

            Core.ModInterpreter? interpreter = CurrentInterpreter;
            bool remoteProxyScripts = interpreter == null && CanUseRemoteProxyScripts();
            if (interpreter == null && !remoteProxyScripts)
                return Task.FromResult(MtcRpcActionResult.Fail("Proxy scripts are not available for the current game."));

            try
            {
                if (interpreter != null)
                    Core.ProxyGameOperations.LoadScript(interpreter, scriptReference);
                else
                    SendProxyMenuCommand($"ss {scriptReference}");

                _parser.Feed($"\x1b[1;36m[JSON-RPC loaded script: {scriptReference}]\x1b[0m\r\n");
                _buffer.Dirty = true;
                RebuildProxyMenu();
                RebuildScriptsMenu();
                return Task.FromResult(MtcRpcActionResult.Ok("Script load requested.", new Dictionary<string, string>
                {
                    ["script"] = scriptReference,
                }));
            }
            catch (Exception ex)
            {
                return Task.FromResult(MtcRpcActionResult.Fail(ex.Message));
            }
        });

    private Task<MtcRpcActionResult> StopMtcRpcScriptAsync(int? id, string? name)
        => InvokeMtcRpcUiAsync(() =>
        {
            Core.ModInterpreter? interpreter = CurrentInterpreter;
            bool remoteProxyScripts = interpreter == null && CanUseRemoteProxyScripts();
            if (interpreter == null && !remoteProxyScripts)
                return Task.FromResult(MtcRpcActionResult.Fail("Proxy scripts are not available for the current game."));

            try
            {
                bool stopped;
                if (interpreter != null && id is { } scriptId)
                {
                    stopped = Core.ProxyGameOperations.StopScriptById(interpreter, scriptId);
                    return Task.FromResult(stopped
                        ? MtcRpcActionResult.Ok($"Script ID {scriptId} stopped.")
                        : MtcRpcActionResult.Fail($"Script ID {scriptId} was not found."));
                }

                if (interpreter != null && !string.IsNullOrWhiteSpace(name))
                {
                    stopped = Core.ProxyGameOperations.StopScriptByName(interpreter, name);
                    return Task.FromResult(stopped
                        ? MtcRpcActionResult.Ok($"Script '{name}' stopped.")
                        : MtcRpcActionResult.Fail($"Script '{name}' was not found."));
                }

                if (remoteProxyScripts && id is { } remoteId)
                {
                    SendProxyMenuCommand($"sk {remoteId}");
                    return Task.FromResult(MtcRpcActionResult.Ok($"Remote proxy kill requested for script ID {remoteId}."));
                }

                return Task.FromResult(MtcRpcActionResult.Fail("Stopping a remote script by name is not supported; use id."));
            }
            catch (Exception ex)
            {
                return Task.FromResult(MtcRpcActionResult.Fail(ex.Message));
            }
        });

    private Task<bool> ApproveMtcRpcActionAsync(string action, string details)
        => InvokeMtcRpcUiAsync(() => ShowConfirmAsync(
            "JSON-RPC Action Approval",
            $"{action}\n\n{details}\n\nAllow this JSON-RPC client action?",
            "Allow",
            "Reject"));

    private bool IsMtcRpcConnected()
        => _gameInstance?.IsConnected == true || _telnet.IsConnected;

    private Task<T> InvokeMtcRpcUiAsync<T>(Func<Task<T>> action)
    {
        var owner = ResolveCurrentMtcTabContext();
        var runtimeContext = Core.GlobalModules.CurrentContext;
        if (Dispatcher.UIThread.CheckAccess())
        {
            owner ??= FindMtcTabForRuntimeContext(runtimeContext) ?? ActiveMtcTab;
            return ExecuteInOptionalMtcTabSessionAsync(owner, action);
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                var resolvedOwner = owner
                    ?? FindMtcTabForRuntimeContext(runtimeContext)
                    ?? ActiveMtcTab;
                tcs.SetResult(await ExecuteInOptionalMtcTabSessionAsync(resolvedOwner, action).ConfigureAwait(true));
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }
}
