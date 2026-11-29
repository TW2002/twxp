using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Core = TWXProxy.Core;

namespace MTC;

public partial class MainWindow
{
    private string _lastGameAgentShipStatusSignature = string.Empty;
    private DateTime _lastGameAgentShipStatusUtc = DateTime.MinValue;
    private MtcTabPrototype? _assistantSurfaceOwner;
    private Border? _classicAssistantHost;
    private ContentControl? _deckAssistantHost;
    private double _assistantWorkspaceHeight;
    private double? _classicAssistantHeight;
    private double? _deckAssistantHeight;
    private const double AssistantMinimumHeight = 155;
    private const double AssistantChromeHeight = 100;

    private static double ExpandedAssistantHeight(double previousHeight)
        => 2 * previousHeight - AssistantChromeHeight + GameAgentWindow.ResizeGripHeight;

    private void OpenGameAgentWindow()
    {
        if (ActiveMtcTab is not { IsLiveSession: true } owner) return;
        if (!_useCommandDeckSkin || _appPrefs.CommandDeckShowTacticalMap)
            owner.AssistantPopupOpen = !owner.AssistantPopupOpen;
        RefreshGameAgentSurface();
        if (ReferenceEquals(owner, _assistantSurfaceOwner)) owner.GameAgentWindow?.FocusAssistant();
        else FocusActiveTerminal();
    }

    private Control BuildAssistantWorkspace()
    {
        _classicAssistantHost = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(8), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1), BorderBrush = HudEdge,
            Background = HudFrame, IsVisible = false, ClipToBounds = true,
        };
        var workspace = new Grid { Children = { _shellHost, _classicAssistantHost } };
        workspace.SizeChanged += (_, e) =>
        {
            _classicAssistantHost.Width = Math.Clamp(e.NewSize.Width - 16, 0, 460);
            _assistantWorkspaceHeight = e.NewSize.Height;
            ApplyAssistantHeight(docked: false);
        };
        return workspace;
    }

    private void ApplyAssistantHeight(bool docked, double? requestedHeight = null)
    {
        if (docked && _deckAssistantHost != null && _commandDeckRight != null)
        {
            double available = Math.Max(0, _commandDeckRight.Bounds.Height - 48);
            double defaultHeight = ExpandedAssistantHeight(Math.Max(AssistantMinimumHeight, _commandDeckRight.Bounds.Height * 2 / 9));
            double height = Math.Clamp(requestedHeight ?? _deckAssistantHeight ?? defaultHeight,
                Math.Min(AssistantMinimumHeight, available), available);
            if (requestedHeight.HasValue) _deckAssistantHeight = height;
            _deckAssistantHost.Height = height;
        }
        else if (!docked && _classicAssistantHost != null)
        {
            double available = Math.Max(0, _assistantWorkspaceHeight - 16);
            double height = Math.Clamp(requestedHeight ?? _classicAssistantHeight ?? ExpandedAssistantHeight(548),
                Math.Min(AssistantMinimumHeight, available), available);
            if (requestedHeight.HasValue) _classicAssistantHeight = height;
            _classicAssistantHost.Height = height;
        }
    }

    private void RefreshGameAgentSurface()
    {
        if (_classicAssistantHost == null && _deckAssistantHost == null) return;

        var owner = ActiveMtcTab;
        bool docked = _useCommandDeckSkin && !_appPrefs.CommandDeckShowTacticalMap && _deckAssistantHost != null;
        string game = owner is { IsLiveSession: true } && Volatile.Read(ref owner.Closed) == 0
            ? GetAssistantGameIdentity(owner) : string.Empty;
        bool show = game.Length > 0 && (docked || owner!.AssistantPopupOpen);
        if (owner?.GameAgentWindow != null && owner.AssistantGameName != game)
            CloseAssistantPanel(owner);
        if (!show || !ReferenceEquals(owner, _assistantSurfaceOwner))
        {
            _assistantSurfaceOwner?.GameAgentWindow?.Suspend();
            _assistantSurfaceOwner?.GameAgent.Deactivate();
            _assistantSurfaceOwner = null;
        }

        GameAgentWindow? panel = show ? owner!.GameAgentWindow ??= CreateAssistantPanel(owner!, game) : null;
        if (_classicAssistantHost != null && (!show || docked || !ReferenceEquals(_classicAssistantHost.Child, panel)))
        {
            _classicAssistantHost.Child = null;
            _classicAssistantHost.IsVisible = false;
        }
        if (_deckAssistantHost != null && (!show || !docked || !ReferenceEquals(_deckAssistantHost.Content, panel)))
            _deckAssistantHost.Content = null;
        if (panel == null) return;

        panel.SetDocked(docked);
        ApplyAssistantHeight(docked);
        if (docked && !ReferenceEquals(_deckAssistantHost!.Content, panel))
            _deckAssistantHost.Content = panel;
        else if (!docked && _classicAssistantHost != null && !ReferenceEquals(_classicAssistantHost.Child, panel))
        {
            _classicAssistantHost.Child = panel;
            _classicAssistantHost.IsVisible = true;
        }
        _assistantSurfaceOwner = owner;
        if (!owner!.GameAgent.IsActive) owner.GameAgent.Activate(game);
    }

    private string GetAssistantGameIdentity(MtcTabPrototype owner)
    {
        // Profile selection updates the bound fields before the tab is captured.
        string name = ReferenceEquals(owner, _boundMtcTab)
            ? GetConfiguredGameName(_embeddedGameName, _embeddedGameConfig, _state)
            : GetConfiguredGameName(owner.EmbeddedGameName, owner.EmbeddedGameConfig, owner.State);
        return string.IsNullOrWhiteSpace(name) ? string.Empty : NormalizeGameName(name);
    }

    private GameAgentWindow CreateAssistantPanel(MtcTabPrototype owner, string game)
    {
        owner.AssistantGameName = game;
        return new GameAgentWindow(
            () => ExecuteInOptionalMtcTabSession(owner, () =>
            {
                if (Volatile.Read(ref owner.Closed) != 0 || GetAssistantGameIdentity(owner) != game)
                    throw new InvalidOperationException("This proxy session is no longer available.");
                return BuildGameAgentContextSnapshot(game);
            }),
            (command, appendEnter) => SendMtcRpcCommandAsync(owner, command, appendEnter),
            command => ExecuteInOptionalMtcTabSessionAsync(owner, () => ExecuteGameAgentMombotCommandAsync(command)),
            _appPrefs, game,
            () =>
            {
                owner.AssistantPopupOpen = false;
                RefreshGameAgentSurface();
                FocusActiveTerminal();
            },
            name => ExecuteInOptionalMtcTabSession(owner, () =>
                _mombot.ResolveAssistantScript(name) is { } found
                    ? GameAgentWorkspace.Describe(found.Root, found.Canonical, found.Module.FullPath) : null),
            () => owner.Mombot.ReadAssistantCatalog(),
            () => ExecuteInOptionalMtcTabSession(owner, () => _gameInstance?.Logger.LogDirectory ??
                AppPaths.GetDebugLogDir(GetEffectiveProxyScriptDirectory())),
            (context, question, token) => TwxdbAssistantService.QueryAsync(context, question, _appPrefs.GameAgentTwxdbPort, token),
            approval => ExecuteInOptionalMtcTabSessionAsync(owner, () => ExecuteApprovedAssistantScriptAsync(owner, approval)),
            () => ExecuteInOptionalMtcTabSession<object?>(owner, () => _gameInstance),
            (context, question, token) => TwxdbAssistantService.TryQueryAsync(context, question, _appPrefs.GameAgentTwxdbPort, token),
            ApplyAssistantHeight,
            token => TwxdbAssistantService.WarmupAsync(_appPrefs.GameAgentTwxdbPort, token),
            (gameName, entity, field, values, token) =>
                TwxdbAssistantService.CountSavedRecordsAsync(gameName, entity, field, values, _appPrefs.GameAgentTwxdbPort, token));
    }

    private void CloseAssistantPanel(MtcTabPrototype owner)
    {
        if (owner.GameAgentWindow is not { } panel) return;
        panel.Suspend();
        if (ReferenceEquals(_classicAssistantHost?.Child, panel))
        {
            _classicAssistantHost!.Child = null;
            _classicAssistantHost.IsVisible = false;
        }
        if (ReferenceEquals(_deckAssistantHost?.Content, panel)) _deckAssistantHost!.Content = null;
        if (ReferenceEquals(owner, _assistantSurfaceOwner)) _assistantSurfaceOwner = null;
        owner.GameAgentWindow = null;
        owner.AssistantGameName = string.Empty;
        owner.GameAgent.Deactivate();
    }

    private async Task<MtcRpcActionResult> ExecuteApprovedAssistantScriptAsync(MtcTabPrototype owner, GameAgentScriptApproval approval)
    {
        if (!ReferenceEquals(owner, ActiveMtcTab) || Volatile.Read(ref owner.Closed) != 0 ||
            _gameInstance is not { IsConnected: true } connection || !ReferenceEquals(connection, approval.Connection) || !_mombot.IsAttached ||
            !owner.MombotLocalDispatchTail.IsCompleted || _mombotStartupDataGatherRunning ||
            IsNativeMombotRefreshScriptLoaded())
            return MtcRpcActionResult.Fail("The selected proxy is not ready to run this script.");

        var current = BuildGameAgentContextSnapshot(GetAssistantGameIdentity(owner));
        if (GameAgentWorkspace.ValidateExecution(approval, current) is { } error)
            return MtcRpcActionResult.Fail(error);
        if (!GameAgentWorkspace.TrySplitCommand(approval.Command, out string name, out string arguments) ||
            _mombot.ResolveAssistantScript(name) is not { } found || found.Module.FullPath != approval.Source)
            return MtcRpcActionResult.Fail("The installed script changed after preview.");

        RecordMombotCommandHistory(approval.Command);
        var runtime = owner.RuntimeContext;
        string approvedLine = Core.ScriptRef.GetCurrentLine(runtime);
        var execution = Task.Run(() =>
        {
            using var scope = Core.GlobalModules.UseRuntimeContext(runtime);
            if (Volatile.Read(ref owner.Closed) != 0 || !ReferenceEquals(Core.GlobalModules.TWXServer, connection) ||
                !connection.IsConnected || Volatile.Read(ref _activeMtcTabId) != owner.Id ||
                Core.ScriptRef.GetCurrentLine(runtime) != approvedLine)
                return MtcRpcActionResult.Fail("The proxy connection or prompt changed. The script was not sent.");
            var result = owner.Mombot.ExecuteApprovedAssistantScript(found.Canonical, arguments, approval.Source);
            if (!result.Success)
                return MtcRpcActionResult.Fail(result.Message);
            return MtcRpcActionResult.Ok($"Mombot accepted the submission of {approval.Command} for {approval.Context.GameName}.");
        });
        owner.MombotLocalDispatchTail = execution;
        try { return await execution; }
        finally
        {
            if (Volatile.Read(ref owner.Closed) == 0)
                PostToMtcTabSession(owner, ApplyMombotExecutionRefresh);
        }
    }

    private async Task OpenGameAgentReplayWindowAsync()
    {
        var owner = ActiveMtcTab;
        string? path = await PickProxyOpenPathAsync(
            "Open Game Agent Event Log",
            "Game Agent Events",
            "*.jsonl");
        RebindMtcTabSessionAfterAwait(owner);
        if (string.IsNullOrWhiteSpace(path))
            return;

        owner?.GameAgentReplayWindow?.Close();
        var window = new GameAgentReplayWindow(path);
        window.Closed += (_, _) =>
        {
            if (owner != null && ReferenceEquals(owner.GameAgentReplayWindow, window))
                owner.GameAgentReplayWindow = null;
        };
        if (owner != null)
            owner.GameAgentReplayWindow = window;
        ShowMtcTabOwnedWindow(owner, window, activate: false);
    }

    private Task<MtcRpcActionResult> ExecuteGameAgentMombotCommandAsync(string command)
        => InvokeMtcRpcUiAsync(async () =>
        {
            string input = (command ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(input))
                return MtcRpcActionResult.Fail("Mombot command is required.");

            MTC.mombot.mombotStatusSnapshot snapshot = _mombot.GetStatusSnapshot();
            if (!snapshot.Enabled)
                return MtcRpcActionResult.Fail("Native MTC Mombot is not enabled; mombot commands are unavailable.");
            if (!snapshot.AcceptSelfCommands)
                return MtcRpcActionResult.Fail("Native MTC Mombot is not accepting local/self commands.");

            try
            {
                await ExecuteMombotLocalInputAsync(input);
                return MtcRpcActionResult.Ok("Mombot command submitted through the native MTC mombot dispatcher.", new Dictionary<string, string>
                {
                    ["command"] = input,
                });
            }
            catch (Exception ex)
            {
                return MtcRpcActionResult.Fail(ex.Message);
            }
        });

    private async Task ConfigureGameAgentAsync()
    {
        var window = new GameAgentConfigWindow(_appPrefs) { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        await window.ShowDialog<bool>(this);
    }

    private GameAgentContextSnapshot BuildGameAgentContextSnapshot(string gameName)
    {
        _gameAgent.SetGameName(gameName);
        GameAgentBotSnapshot bot = BuildGameAgentBotSnapshot();
        string[] onlinePlayers = BuildGameAgentOnlinePlayersSnapshot();
        IReadOnlyList<Core.RunningScriptInfo> runningScripts = BuildGameAgentRunningScriptsSnapshot();

        return _gameAgent.BuildContextSnapshot(
            _state,
            _sessionDb,
            bot,
            onlinePlayers,
            runningScripts,
            gameName: gameName);
    }

    private GameAgentBotSnapshot BuildGameAgentBotSnapshot()
    {
        try
        {
            MTC.mombot.mombotStatusSnapshot snapshot = _mombot.GetStatusSnapshot();
            return new GameAgentBotSnapshot
            {
                NativeMombotRunning = _mombot.Enabled,
                ExternalBotName = _gameInstance?.ActiveBotName ?? string.Empty,
                BotName = snapshot.BotName,
                TeamName = snapshot.TeamName,
                Mode = snapshot.Mode,
                LastLoadedModule = snapshot.LastLoadedModule,
                WatcherAttached = snapshot.WatcherAttached,
                AcceptsSelfCommands = snapshot.AcceptSelfCommands,
                AcceptsSubspaceCommands = snapshot.AcceptSubspaceCommands,
                AcceptsPrivateCommands = snapshot.AcceptPrivateCommands,
            };
        }
        catch
        {
            return new GameAgentBotSnapshot
            {
                NativeMombotRunning = false,
                ExternalBotName = _gameInstance?.ActiveBotName ?? string.Empty,
            };
        }
    }

    private string[] BuildGameAgentOnlinePlayersSnapshot()
    {
        try
        {
            return _onlinePlayers.ToArray();
        }
        catch
        {
            return [];
        }
    }

    private IReadOnlyList<Core.RunningScriptInfo> BuildGameAgentRunningScriptsSnapshot()
    {
        try
        {
            return Core.ProxyGameOperations.GetRunningScripts(CurrentInterpreter);
        }
        catch
        {
            return [];
        }
    }

    private void ObserveGameAgentServerLine(MtcTabPrototype? owner, string plainText, string ansiText, bool? isPrompt = null)
    {
        if (owner is null || Volatile.Read(ref owner.Closed) != 0)
            return;

        bool stream = owner.JsonRpcServer?.HasSubscribedClients == true;
        if (!stream && !IsGameAgentWindowActive(owner))
            return;
        string normalized = NormalizeGameAgentText(plainText);
        if (string.IsNullOrWhiteSpace(normalized))
            return;

        bool prompt = isPrompt ?? LooksLikeAgentPrompt(normalized);
        string game = GetGameAgentGameName(owner);
        owner.GameAgent.SetGameName(game);
        owner.GameAgent.Record(new GameAgentEvent
        {
            GameName = game,
            Kind = prompt ? GameAgentEventKind.ServerPrompt : GameAgentEventKind.ServerLine,
            PlainText = normalized,
            AnsiText = ansiText ?? string.Empty,
            CurrentSector = owner.State.Sector,
            PromptSurface = prompt ? ResolveGameAgentPromptSurface(normalized) : string.Empty,
        }, allowInMemoryOnly: stream);
    }

    private bool IsGameAgentActiveForCurrentTab()
    {
        var owner = ResolveCurrentMtcTabContext();
        return IsGameAgentWindowActive(owner) && owner!.GameAgent.IsActive;
    }

    private static bool IsGameAgentWindowActive(MtcTabPrototype? owner)
    {
        // The embedded server reader calls this before queueing observations.
        // Avalonia visibility belongs to the UI thread; the recorder's locked
        // active state tracks the window lifetime and is safe on that reader.
        return owner?.GameAgent.IsActive == true;
    }

    private void ObserveGameAgentClientInput(byte[] bytes)
    {
        if (bytes.Length == 0)
            return;

        var owner = ResolveCurrentMtcTabContext();
        bool recording = IsGameAgentWindowActive(owner);
        bool stream = owner?.JsonRpcServer?.HasSubscribedClients == true;
        if (!recording && !stream)
            return;

        // Headless observers need the input boundary, but not the user's keystrokes.
        bool redact = !recording || (!_state.Connected && LooksLikeSensitiveLoginInput(bytes));
        string text = redact
            ? (recording ? "[redacted while disconnected]" : "[terminal input]")
            : FormatGameAgentInput(bytes);

        if (string.IsNullOrWhiteSpace(text))
            return;

        _gameAgent.SetGameName(GetGameAgentGameName());
        _gameAgent.Record(new GameAgentEvent
        {
            GameName = GetGameAgentGameName(),
            Kind = GameAgentEventKind.ClientInput,
            PlainText = text,
            CurrentSector = _state.Sector,
            Metadata = new Dictionary<string, string>
            {
                ["bytes"] = bytes.Length.ToString(),
                ["redacted"] = redact ? "true" : "false",
                // Preserve CR/control boundaries for event-to-action training.
                // PlainText is display-normalized and cannot reconstruct a macro.
                ["inputHex"] = redact ? string.Empty : Convert.ToHexString(bytes),
            },
        }, allowInMemoryOnly: stream);
    }

    private void ObserveGameAgentConnectionChanged(bool connected)
    {
        if (!IsGameAgentActiveForCurrentTab())
            return;

        _gameAgent.SetGameName(GetGameAgentGameName());
        _gameAgent.Record(new GameAgentEvent
        {
            GameName = GetGameAgentGameName(),
            Kind = connected ? GameAgentEventKind.Connected : GameAgentEventKind.Disconnected,
            PlainText = connected ? "Connected" : "Disconnected",
            CurrentSector = _state.Sector,
            Metadata = new Dictionary<string, string>
            {
                ["host"] = _state.Host,
                ["port"] = _state.Port.ToString(),
                ["embeddedProxy"] = _state.EmbeddedProxy ? "true" : "false",
            },
        });
    }

    private void ObserveGameAgentCurrentSectorChanged(int sector)
    {
        if (!IsGameAgentActiveForCurrentTab())
            return;

        _gameAgent.SetGameName(GetGameAgentGameName());
        _gameAgent.Record(new GameAgentEvent
        {
            GameName = GetGameAgentGameName(),
            Kind = GameAgentEventKind.CurrentSectorChanged,
            PlainText = $"Current sector changed to {sector}",
            CurrentSector = sector,
        });
    }

    private void ObserveGameAgentShipStatus(Core.ShipStatus status)
    {
        if (!IsGameAgentActiveForCurrentTab())
            return;

        string signature = string.Join('|',
            status.CurrentSector,
            status.Credits,
            status.Fighters,
            status.Shields,
            status.HoldsEmpty,
            status.TotalHolds,
            status.ShipName,
            status.ShipType);

        DateTime now = DateTime.UtcNow;
        if (string.Equals(signature, _lastGameAgentShipStatusSignature, StringComparison.Ordinal))
            return;

        if (_lastGameAgentShipStatusUtc != DateTime.MinValue &&
            (now - _lastGameAgentShipStatusUtc).TotalMilliseconds < 500)
        {
            return;
        }

        _lastGameAgentShipStatusSignature = signature;
        _lastGameAgentShipStatusUtc = now;

        _gameAgent.SetGameName(GetGameAgentGameName());
        _gameAgent.Record(new GameAgentEvent
        {
            GameName = GetGameAgentGameName(),
            Kind = GameAgentEventKind.ShipStatus,
            PlainText = $"Ship status updated: sector {status.CurrentSector}, credits {status.Credits:N0}, fighters {status.Fighters:N0}, shields {status.Shields:N0}",
            CurrentSector = status.CurrentSector > 0 ? status.CurrentSector : _state.Sector,
            Metadata = new Dictionary<string, string>
            {
                ["turns"] = status.Turns.ToString(),
                ["credits"] = status.Credits.ToString(),
                ["fighters"] = status.Fighters.ToString(),
                ["shields"] = status.Shields.ToString(),
                ["holdsEmpty"] = status.HoldsEmpty.ToString(),
                ["holdsTotal"] = status.TotalHolds.ToString(),
                ["shipName"] = status.ShipName ?? string.Empty,
                ["shipType"] = status.ShipType ?? string.Empty,
            },
        });
    }

    private string GetGameAgentGameName(MtcTabPrototype? owner = null)
    {
        string name = owner is null
            ? GetConfiguredGameName(_embeddedGameName, _embeddedGameConfig, _state)
            : GetConfiguredGameName(owner.EmbeddedGameName, owner.EmbeddedGameConfig, owner.State);
        if (string.IsNullOrWhiteSpace(name))
            name = DeriveGameName(owner);

        return Core.SharedPaths.SanitizeFileComponent(name);
    }

    private static bool LooksLikeAgentPrompt(string line)
    {
        string normalized = NormalizeGameAgentText(line);
        if (string.IsNullOrWhiteSpace(normalized))
            return false;

        return GameAgentPromptClassifier.IsEconomicPrompt(normalized) ||
               GameAgentPromptClassifier.IsMissionPrompt(normalized) ||
               normalized.Contains("(?=Help)?", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Command [TL=", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Citadel command", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Computer command", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Corporate command", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Planet command", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Port command", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("Sub-space radio", StringComparison.OrdinalIgnoreCase) ||
               normalized.EndsWith("Your choice?", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveGameAgentPromptSurface(string line)
    {
        string normalized = NormalizeGameAgentText(line);
        if (normalized.StartsWith("Command [TL=", StringComparison.OrdinalIgnoreCase))
            return "Command";

        int commandIndex = normalized.IndexOf(" command", StringComparison.OrdinalIgnoreCase);
        if (commandIndex > 0)
            return normalized[..commandIndex].Trim();

        if (normalized.StartsWith("Sub-space radio", StringComparison.OrdinalIgnoreCase))
            return "Sub-space radio";

        return normalized.Length <= 80 ? normalized : normalized[..80];
    }

    private static string NormalizeGameAgentText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        return Core.AnsiCodes.NormalizeTerminalText(text)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .TrimEnd('\n');
    }

    private static bool LooksLikeSensitiveLoginInput(byte[] bytes)
    {
        if (bytes.Length > 64)
            return true;

        string text = Encoding.Latin1.GetString(bytes).Trim();
        if (text.Length == 0)
            return false;

        return !text.Contains(' ', StringComparison.Ordinal) &&
               text.Any(char.IsLetterOrDigit) &&
               text.Length >= 3;
    }

    private static string FormatGameAgentInput(byte[] bytes)
    {
        string text = NormalizeGameAgentText(Encoding.Latin1.GetString(bytes));
        if (!string.IsNullOrWhiteSpace(text))
            return text;

        if (bytes.Any(value => value == (byte)'\r' || value == (byte)'\n'))
            return "<ENTER>";

        if (bytes.Length == 1 && bytes[0] == 0x1B)
            return "<ESC>";

        return Convert.ToHexString(bytes);
    }
}
