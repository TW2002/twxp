using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace MTC;

internal sealed class GameAgentWindow : UserControl
{
    private readonly Func<GameAgentContextSnapshot> _getContext;
    private readonly Func<string, bool, Task<MtcRpcActionResult>> _sendCommandAsync;
    private readonly Func<string, Task<MtcRpcActionResult>> _executeMombotCommandAsync;
    private readonly AppPreferences _preferences;
    private readonly IGameAgentModel _localModel = new LocalObserverGameAgentModel();
    private readonly TextBox _conversationBox;
    private readonly TextBox _inputBox;
    private readonly TextBox _contextBox;
    private readonly TextBlock _statusText;
    private readonly Button _autoStepButton;
    private readonly Button _autoRunButton;
    private readonly Button _stopAutomationButton;
    private readonly Button _close;
    private readonly StackPanel _launchPreview;
    private readonly TextBlock _launchText;
    private readonly Func<string, GameAgentScriptInfo?> _describeScript;
    private readonly Func<IReadOnlyList<GameAgentScriptInfo>> _readCatalog;
    private readonly Func<string> _getLogDirectory;
    private readonly Func<GameAgentContextSnapshot, string, CancellationToken, Task<string>> _queryDatabase;
    private readonly Func<GameAgentContextSnapshot, string, CancellationToken, Task<string?>>? _tryQueryDatabase;
    private readonly Func<CancellationToken, Task>? _warmupDatabase;
    private readonly Func<string, string, string, string[], CancellationToken, Task<string>>? _countSavedRecords;
    private readonly GameAgentConversation _conversation = new();
    private readonly Func<GameAgentScriptApproval, Task<MtcRpcActionResult>> _runApprovedScript;
    private readonly Func<object?> _getConnection;
    private GameAgentScriptApproval? _pendingScript;
    private CancellationTokenSource? _requestCts;
    private CancellationTokenSource? _automationCts;
    internal const double ResizeGripHeight = 8;

    public GameAgentWindow(
        Func<GameAgentContextSnapshot> getContext,
        Func<string, bool, Task<MtcRpcActionResult>> sendCommandAsync,
        Func<string, Task<MtcRpcActionResult>> executeMombotCommandAsync,
        AppPreferences preferences,
        string gameTitle,
        Action dismiss,
        Func<string, GameAgentScriptInfo?> describeScript,
        Func<IReadOnlyList<GameAgentScriptInfo>> readCatalog,
        Func<string> getLogDirectory,
        Func<GameAgentContextSnapshot, string, CancellationToken, Task<string>> queryDatabase,
        Func<GameAgentScriptApproval, Task<MtcRpcActionResult>> runApprovedScript,
        Func<object?> getConnection,
        Func<GameAgentContextSnapshot, string, CancellationToken, Task<string?>>? tryQueryDatabase = null,
        Action<bool, double?>? resize = null,
        Func<CancellationToken, Task>? warmupDatabase = null,
        Func<string, string, string, string[], CancellationToken, Task<string>>? countSavedRecords = null)
    {
        _getContext = getContext;
        _sendCommandAsync = sendCommandAsync;
        _executeMombotCommandAsync = executeMombotCommandAsync;
        _preferences = preferences;
        _describeScript = describeScript;
        _readCatalog = readCatalog;
        _getLogDirectory = getLogDirectory;
        _queryDatabase = queryDatabase;
        _tryQueryDatabase = tryQueryDatabase;
        _warmupDatabase = warmupDatabase;
        _countSavedRecords = countSavedRecords;
        _runApprovedScript = runApprovedScript;
        _getConnection = getConnection;
        Background = new SolidColorBrush(Color.FromRgb(0x07, 0x12, 0x17));

        _conversationBox = BuildReadOnlyBox("");
        _contextBox = BuildReadOnlyBox("");
        _contextBox.Height = 260;

        _inputBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 42,
            MaxHeight = 80,
            Watermark = "Ask about this game...",
            Background = new SolidColorBrush(Color.FromRgb(0x03, 0x1d, 0x26)),
            Foreground = Brushes.Gainsboro,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x12, 0x5e, 0x70)),
            Padding = new Thickness(8),
        };
        _inputBox.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);

        var askButton = AssistantButton("Send", primary: true);
        askButton.Click += (_, _) => Submit();

        var refreshButton = new Button
        {
            Content = "Refresh Context",
            MinWidth = 140,
            Height = 32,
        };
        refreshButton.Click += (_, _) => RefreshContext();

        var snapshotButton = new Button
        {
            Content = "Save Snapshot",
            MinWidth = 130,
            Height = 32,
        };
        snapshotButton.Click += (_, _) => SaveSnapshot();

        var sampleButton = new Button
        {
            Content = "Export Sample",
            MinWidth = 130,
            Height = 32,
        };
        sampleButton.Click += (_, _) => ExportTrainingSample();

        _autoStepButton = new Button
        {
            Content = "Run Request",
            MinWidth = 110,
            Height = 32,
            IsVisible = false,
        };
        _autoStepButton.Click += (_, _) => Submit();

        _autoRunButton = new Button
        {
            Content = "Run Suggested Action",
            MinWidth = 110,
            Height = 32,
            IsVisible = false,
        };
        _autoRunButton.Click += async (_, _) => await RunCopilotSuggestionAsync(10);

        _stopAutomationButton = AssistantButton("Stop");
        _stopAutomationButton.IsVisible = false;
        _stopAutomationButton.Click += (_, _) =>
        {
            _requestCts?.Cancel();
            StopAutomation();
        };

        var clearButton = new Button
        {
            Content = "Clear",
            MinWidth = 100,
            Height = 32,
        };
        clearButton.Click += (_, _) =>
        {
            _conversation.Clear();
            _conversationBox.Text = BuildWelcomeMessage();
        };

        _statusText = new TextBlock
        {
            IsVisible = false,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8a, 0xb8, 0xc0)),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        _statusText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
                _statusText.IsVisible = !string.IsNullOrWhiteSpace(_statusText.Text);
        };

        var tools = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                WithControlMargin(refreshButton),
                WithControlMargin(snapshotButton),
                WithControlMargin(sampleButton),
                WithControlMargin(clearButton),
            },
        };

        _close = AssistantButton("\u00d7");
        _close.Click += (_, _) => dismiss();
        ToolTip.SetTip(_close, "Close MTC Assistant");
        var modelButton = AssistantButton("\u2699");
        ToolTip.SetTip(modelButton, "Model and live context");
        Avalonia.Automation.AutomationProperties.SetName(modelButton, "Model and live context");
        var helpButton = AssistantButton("?");
        ToolTip.SetTip(helpButton, "About MTC Assistant");
        Avalonia.Automation.AutomationProperties.SetName(helpButton, "About MTC Assistant");
        helpButton.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is MainWindow owner)
            {
                await owner.ShowMessageAsync("About MTC Assistant",
                    "MTC Assistant uses built-in AI to answer basic questions about the saved TWX database, including sectors, ports, fighters, and planets.\n\n" +
                    "For more complex questions or to plan actions, connect your own language model or an external provider in Assistant settings.");
            }
        };
        var header = new DockPanel { LastChildFill = true };
        header.Children.Add(_close.WithDock(Dock.Right));
        header.Children.Add(modelButton.WithDock(Dock.Right));
        header.Children.Add(helpButton.WithDock(Dock.Right));
        header.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "MTC Assistant", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White },
                new TextBlock { Text = gameTitle, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = _statusText.Foreground },
            },
        });
        _launchText = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gainsboro };
        var approve = AssistantButton("Run script", primary: true);
        approve.Click += async (_, _) => await RunApprovedScriptAsync();
        var cancel = AssistantButton("Cancel");
        cancel.Click += (_, _) => ClearPreview();
        _launchPreview = new StackPanel
        {
            IsVisible = false, Spacing = 4,
            Children = { _launchText, new WrapPanel { Children = { WithControlMargin(approve), WithControlMargin(cancel) } } },
        };
        modelButton.Click += async (_, _) =>
        {
            if (tools.Parent != null || TopLevel.GetTopLevel(this) is not Window owner) return;
            SafeRefreshContext("Could not load the live game context");
            var gameDetails = new StackPanel { Spacing = 8, Children = { tools, _contextBox } };
            var dialog = new GameAgentConfigWindow(_preferences, gameDetails)
            {
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) dialog.Close(false);
            };
            try { await dialog.ShowDialog<bool>(owner); }
            finally { gameDetails.Children.Clear(); }
        };
        var composer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 5 };
        composer.Children.Add(_inputBox);
        composer.Children.Add(_stopAutomationButton.WithColumn(1));
        composer.Children.Add(askButton.WithColumn(2));
        var mainGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(8), RowSpacing = 6 };
        mainGrid.Children.Add(header);
        mainGrid.Children.Add(_conversationBox.WithRow(1));
        mainGrid.Children.Add(new StackPanel
        {
            Spacing = 5,
            Children = { _statusText, _launchPreview, composer },
        }.WithRow(2));

        if (resize == null)
            Content = mainGrid;
        else
        {
            var surface = new DockPanel();
            surface.Children.Add(BuildResizeGrip(height => resize(!_close.IsVisible, height)).WithDock(Dock.Top));
            surface.Children.Add(mainGrid);
            Content = surface;
        }
        _conversationBox.Text = "";
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && _close.IsVisible)
            {
                e.Handled = true;
                dismiss();
            }
        }, RoutingStrategies.Tunnel);
    }

    private Border BuildResizeGrip(Action<double> resize)
    {
        var grip = new Border
        {
            Height = ResizeGripHeight, Background = Brushes.Transparent, Focusable = true,
            Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
            Child = new Border
            {
                Width = 36, Height = 2, CornerRadius = new CornerRadius(1),
                Background = new SolidColorBrush(Color.FromRgb(0x24, 0x4b, 0x58)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        ToolTip.SetTip(grip, "Resize MTC Assistant vertically");
        Avalonia.Automation.AutomationProperties.SetName(grip, "Resize MTC Assistant vertically");
        IPointer? pointer = null;
        TopLevel? root = null;
        double startY = 0, startHeight = 0;
        grip.PointerPressed += (_, e) =>
        {
            if (pointer != null || !e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed ||
                TopLevel.GetTopLevel(grip) is not { } topLevel) return;
            root = topLevel;
            pointer = e.Pointer;
            startY = e.GetPosition(root).Y;
            startHeight = Bounds.Height;
            pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (e.Pointer != pointer || root == null) return;
            resize(startHeight + startY - e.GetPosition(root).Y);
            e.Handled = true;
        };
        grip.PointerReleased += (_, e) =>
        {
            if (e.Pointer != pointer) return;
            e.Pointer.Capture(null);
            e.Handled = true;
        };
        grip.PointerCaptureLost += (_, _) => { pointer = null; root = null; };
        grip.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down)) return;
            resize(Bounds.Height + (e.Key == Key.Up ? 16 : -16));
            e.Handled = true;
        };
        return grip;
    }

    internal void SetDocked(bool docked)
    {
        _close.IsVisible = !docked;
    }

    internal void FocusAssistant() => _inputBox.Focus();

    internal void Suspend()
    {
        ClearPreview();
        _requestCts?.Cancel();
        StopAutomation();
    }

    public void RefreshContext()
    {
        GameAgentContextSnapshot context = _getContext();
        _contextBox.Text = BuildContextText(context);
    }

    private bool SafeRefreshContext(string failurePrefix)
    {
        try
        {
            RefreshContext();
            return true;
        }
        catch (Exception ex)
        {
            _contextBox.Text = $"{failurePrefix}:\n{ex.Message}";
            _statusText.Text = failurePrefix + ".";
            return false;
        }
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if ((e.Key == Key.Enter || e.Key == Key.Return) &&
            !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            Submit();
        }
    }

    private async void Submit()
    {
        string prompt = _inputBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(prompt) || _requestCts != null || _automationCts != null)
            return;

        _inputBox.Text = string.Empty;
        _statusText.Text = string.Empty;
        ClearPreview();
        GameAgentContextSnapshot context;
        try
        {
            _preferences.ReloadGameAgentPreferences();
            context = _getContext();
            _contextBox.Text = BuildContextText(context);
        }
        catch (Exception ex)
        {
            AppendConversation("Agent", $"Could not load the live game context:\n{ex.Message}");
            return;
        }

        string conversationContext = _conversation.Describe();
        AppendConversation("You", prompt);
        if (TryHandleTeachCommand(prompt, context))
            return;
        _requestCts = new CancellationTokenSource();
        CancellationToken token = _requestCts.Token;
        _stopAutomationButton.IsVisible = true;
        var connection = _getConnection();
        bool fullAutomation = _preferences.GameAgentFullAutomation;
        try
        {
            GameAgentRequest request = GameAgentWorkspace.Route(prompt);
            if (_warmupDatabase != null && request.Kind is not (GameAgentRequestKind.Ask or GameAgentRequestKind.Database))
            {
                await _warmupDatabase(token);
                token.ThrowIfCancellationRequested();
            }
            switch (request.Kind)
            {
                case GameAgentRequestKind.ShipStatus:
                    AppendConversation("Assistant", FormatShipStatus(request.Text, context));
                    return;
                case GameAgentRequestKind.Database:
                    _statusText.Text = $"Querying {context.GameName} via TWXDB...";
                    string result = await _queryDatabase(context, request.Text, token);
                    token.ThrowIfCancellationRequested();
                    AppendConversation("Assistant", result);
                    return;
                case GameAgentRequestKind.GameLog:
                case GameAgentRequestKind.DebugLog:
                    string directory = _getLogDirectory();
                    string log = await Task.Run(() => GameAgentWorkspace.ReadLog(directory, context.GameName,
                        request.Kind == GameAgentRequestKind.DebugLog, request.Text), token);
                    token.ThrowIfCancellationRequested();
                    AppendConversation("Log", log);
                    return;
                case GameAgentRequestKind.Script:
                    string[] words = request.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    string scriptName = words.FirstOrDefault() ?? "";
                    var script = GameAgentWorkspace.IsCommandName(scriptName) ? _describeScript(scriptName) : null;
                    if (script != null && words.Length == 2 && words[1].Equals("source", StringComparison.OrdinalIgnoreCase))
                    {
                        AppendConversation("Mombot", GameAgentWorkspace.ReadSourceExcerpt(script));
                        return;
                    }
                    AppendConversation("Mombot", script == null ? "Name an installed command, for example /script colo."
                        : $"{script.Command}\n{script.Source}\n{(script.Help.Length == 0 ? "Installed help/source is unavailable." : script.Help)}");
                    return;
                case GameAgentRequestKind.Run:
                    PreviewScript(request.Text, context, connection);
                    await RunIfAutomatedAsync(fullAutomation, token);
                    return;
                case GameAgentRequestKind.Catalog:
                    var installed = await Task.Run(_readCatalog, token);
                    token.ThrowIfCancellationRequested();
                    AppendConversation("Mombot", installed.Count == 0 ? "No Mombot commands found."
                        : $"{installed.Count} installed script commands:\n" +
                          string.Join(", ", installed.Select(item => item.Command).Order()));
                    return;
            }

            if (request.Kind == GameAgentRequestKind.History)
            {
                string directory = _getLogDirectory();
                string? sales = await Task.Run(() => GameAgentSales.TryAnswer(prompt, directory, context.GameName,
                    DateOnly.FromDateTime(DateTime.Now), token), token);
                token.ThrowIfCancellationRequested();
                if (sales != null)
                {
                    AppendConversation("Assistant", sales);
                    return;
                }
            }

            if (request.Kind == GameAgentRequestKind.Ask && _tryQueryDatabase != null &&
                await _tryQueryDatabase(context, prompt, token) is { } databaseReply)
            {
                token.ThrowIfCancellationRequested();
                AppendConversation("Assistant", databaseReply);
                return;
            }

            IReadOnlyList<GameAgentScriptInfo> candidates = request.Kind == GameAgentRequestKind.Plan
                ? GameAgentWorkspace.FindScripts(await Task.Run(_readCatalog, token), prompt)
                : [];
            token.ThrowIfCancellationRequested();
            if (candidates.Count > 0 && GetSelectedProviderId() == "local")
            {
                var best = candidates[0];
                AppendConversation("Mombot", $"Relevant command: {best.Command}\n{best.Help}");
                return;
            }
            IGameAgentModel model = BuildActiveModel();
            string? gameLogDirectory = request.Kind is GameAgentRequestKind.Ask or GameAgentRequestKind.History or GameAgentRequestKind.FollowUp
                ? _getLogDirectory() : null;
            _statusText.Text = $"{GameAgentProviders.Find(GetSelectedProviderId()).Label}...";
            GameAgentModelReply reply = await model.AskAsync(new GameAgentModelRequest
            {
                Prompt = prompt,
                Context = context,
                ConversationContext = conversationContext,
                SearchInstalledHelp = gameLogDirectory == null ? null : (query, cancellation) =>
                    Task.Run(() => SearchInstalledHelp(query), cancellation),
                MaxContextCharacters = _preferences.GameAgentContextLimitCharacters,
                ScriptReference = GameAgentPlanning.BuildReference(candidates),
                QueryGameLog = gameLogDirectory == null ? null : (query, cancellation) =>
                    Task.Run(() => GameAgentWorkspace.QueryGameLogs(gameLogDirectory, context.GameName, query,
                        cancellation, _conversation.SaveValues), cancellation),
                CountSavedRecords = gameLogDirectory == null || _countSavedRecords == null ? null :
                    (entity, field, id, cancellation) => _conversation.FindValues(id) is { } values
                        ? _countSavedRecords(context.GameName, entity, field, values, cancellation)
                        : Task.FromResult("That reusable result is unavailable in this conversation. Re-run the source query before counting."),
            }, token);
            token.ThrowIfCancellationRequested();
            if (candidates.Count == 0 || !reply.UsedExternalModel)
            {
                AppendConversation("Assistant", reply.Content);
                return;
            }

            var plan = GameAgentPlanning.ReadDraft(reply.Content, prompt, candidates);
            if (plan == null)
            {
                AppendConversation("Mombot", "Which action and targets should I plan? Matching installed help: " +
                    string.Join(", ", candidates.Select(candidate => candidate.Command)) + ".");
                return;
            }

            plan = GameAgentPlanning.GroundDraft(plan, prompt);
            AppendConversation("Mombot plan", plan.Describe());
            if (plan.Question != null || plan.CommandLine is not { } command) return;
            if (plan.Command == "colo" && plan.Targets.Length > 0)
            {
                AppendConversation("Mombot", "Apply the shown mode and limit separately after verifying and landing on each listed planet.");
                return;
            }
            int? sectorTarget = GameAgentPlanning.ReviewableSector(plan, prompt);
            if (sectorTarget == null && (plan.Targets.Length > 0 ||
                plan.Command is "twarp" or "pwarp" or "mow" || (!fullAutomation && plan.Command != "colo")))
            {
                AppendConversation("Mombot", "Review the targets, starting prompt and limits before running this draft.");
                return;
            }

            var resolved = candidates.Single(candidate => candidate.Command == plan.Command);
            PreviewScript(command, context, connection, resolved.Source, sectorTarget ?? 0);
            await RunIfAutomatedAsync(fullAutomation, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            AppendConversation("Assistant", ex.Message);
        }
        finally
        {
            _requestCts.Dispose();
            _requestCts = null;
            _statusText.Text = "";
            _stopAutomationButton.IsVisible = false;
        }
    }

    private void PreviewScript(string command, GameAgentContextSnapshot context, object? connection,
        string? expectedSource = null, int sectorTarget = 0)
    {
        if (!GameAgentWorkspace.TrySplitCommand(command, out string name, out string args))
        {
            AppendConversation("Assistant", "Enter one installed Mombot command on a single line.");
            return;
        }
        GameAgentScriptInfo? script = _describeScript(name);
        if (script == null)
        {
            AppendConversation("Assistant", $"'{name}' is not a resolved Mombot script for this tab.");
            return;
        }
        if (expectedSource != null && script.Source != expectedSource)
        {
            AppendConversation("Mombot", "The installed script changed while planning. Request the command again.");
            return;
        }
        var pending = new GameAgentScriptApproval($"{script.Command} {args}".TrimEnd(), script.Source, context, connection, sectorTarget);
        if (GameAgentWorkspace.ValidateExecution(pending, context) is { } error)
        {
            AppendConversation("Mombot", error);
            return;
        }
        _pendingScript = pending;
        _launchText.Text = $"{context.GameName} | sector {context.CurrentSector}\n{_pendingScript.Command}";
        ToolTip.SetTip(_launchText, script.Source);
        _launchPreview.IsVisible = true;
    }

    private void ClearPreview()
    {
        _pendingScript = null;
        _launchPreview.IsVisible = false;
    }

    private string SearchInstalledHelp(string query)
    {
        if (GameAgentWorkspace.IsCommandName(query) && _describeScript(query) is { } exact)
            return $"{exact.Command}\n{GameAgentProviders.Trim(exact.Help, 3000)}";
        var matches = GameAgentWorkspace.FindScripts(_readCatalog(), query).Take(5);
        string help = string.Join("\n\n", matches.Select(script =>
            $"{script.Command}\n{GameAgentProviders.Trim(script.Help, 1800)}"));
        return help.Length == 0 ? "No matching installed Mombot help." : help;
    }

    private async Task RunIfAutomatedAsync(bool enabledAtSubmission, CancellationToken token)
    {
        if (!enabledAtSubmission || _pendingScript == null) return;
        token.ThrowIfCancellationRequested();
        _preferences.ReloadGameAgentPreferences();
        if (!_preferences.GameAgentFullAutomation) return;
        AppendConversation("Mombot", $"Full automation is submitting {_pendingScript.Command}.");
        await RunApprovedScriptAsync();
    }

    private async Task RunApprovedScriptAsync()
    {
        if (_pendingScript is not { } pending) return;
        ClearPreview();
        try
        {
            var result = await _runApprovedScript(pending);
            AppendConversation("Mombot", result.Message);
        }
        catch (Exception ex)
        {
            AppendConversation("Mombot", ex.Message);
        }
    }

    private IGameAgentModel BuildActiveModel()
    {
        string provider = GetSelectedProviderId();
        if (provider == "local")
            return _localModel;

        return GameAgentProviders.BuildModel(BuildProviderConfig(provider), _localModel);
    }

    private string GetSelectedProviderId() => AppPreferences.NormalizeGameAgentProvider(_preferences.GameAgentProvider);

    private GameAgentProviderConfig BuildProviderConfig(string provider)
        => new()
        {
            Provider = provider,
            Model = _preferences.ResolveGameAgentModel(provider),
            Port = provider switch
            {
                "ollama" => _preferences.GameAgentOllamaPort,
                "lmstudio" => _preferences.GameAgentLmStudioPort,
                _ => 0,
            },
            ApiKey = _preferences.GetGameAgentApiKey(provider),
        };

    private enum GameAgentActionRequestKind
    {
        MoveToSector,
        FindEnemyShip,
        HoloScan,
        DensityScan,
        QuickStats,
        Redisplay,
        Port,
        Land,
        RawCommand,
    }

    private sealed class GameAgentActionRequest
    {
        public GameAgentActionRequestKind Kind { get; init; }
        public int TargetSector { get; set; }
        public string BotMovementCommand { get; init; } = string.Empty;
        public string RawCommand { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public int MaxSteps { get; init; } = 12;
    }

    private sealed class GameAgentRequestStep
    {
        public string Command { get; init; } = string.Empty;
        public bool AppendEnter { get; init; }
        public string Message { get; init; } = string.Empty;
        public bool UseMombot { get; init; }
        public bool Complete { get; init; }
        public bool Blocked { get; init; }
        public int DelayMs { get; init; } = 850;

        public static GameAgentRequestStep Done(string message)
            => new()
            {
                Complete = true,
                Message = message,
            };

        public static GameAgentRequestStep Block(string message)
            => new()
            {
                Blocked = true,
                Message = message,
            };
    }

    private void SaveSnapshot()
    {
        try
        {
            GameAgentContextSnapshot context = _getContext();
            string path = GameAgentRuntime.ExportSnapshot(context);
            _statusText.Text = $"Snapshot saved: {path}";
            AppendConversation("Agent", $"Saved current observer snapshot:\n{path}");
            SafeRefreshContext("Could not refresh the live game context");
        }
        catch (Exception ex)
        {
            _statusText.Text = "Snapshot failed.";
            AppendConversation("Agent", $"Could not save the observer snapshot:\n{ex.Message}");
        }
    }

    private void ExportTrainingSample()
    {
        try
        {
            GameAgentContextSnapshot context = _getContext();
            string path = GameAgentRuntime.ExportTrainingSample(context);
            _statusText.Text = $"Training sample exported: {path}";
            AppendConversation("Agent", $"Exported offline training sample:\n{path}");
            SafeRefreshContext("Could not refresh the live game context");
        }
        catch (Exception ex)
        {
            _statusText.Text = "Training sample export failed.";
            AppendConversation("Agent", $"Could not export the training sample:\n{ex.Message}");
        }
    }

    private async Task RunActionRequestAsync(GameAgentActionRequest request)
    {
        if (_automationCts != null)
        {
            AppendConversation("Agent", "A request is already running. Press Stop first.");
            return;
        }

        _automationCts = new CancellationTokenSource();
        SetAutomationControls(running: true);
        CancellationToken token = _automationCts.Token;
        try
        {
            AppendConversation("Agent", $"Executing request: {request.Description}");
            for (int step = 1; step <= request.MaxSteps; step++)
            {
                token.ThrowIfCancellationRequested();
                GameAgentContextSnapshot context = _getContext();
                _contextBox.Text = BuildContextText(context);

                GameAgentRequestStep next = PlanNextRequestStep(request, context, step);
                if (next.Complete)
                {
                    AppendConversation("Agent", next.Message);
                    _statusText.Text = "Request complete.";
                    return;
                }
                if (next.Blocked)
                {
                    AppendConversation("Agent", next.Message + "\nType `teach <command> <note>` if you want this case captured as a correction.");
                    _statusText.Text = "Request stopped.";
                    return;
                }

                _statusText.Text = $"Request step {step}: sending {DisplayAction(next.Command)}.";
                MtcRpcActionResult result = next.UseMombot
                    ? await _executeMombotCommandAsync(next.Command)
                    : await _sendCommandAsync(next.Command, next.AppendEnter);
                token.ThrowIfCancellationRequested();
                if (!result.Success)
                {
                    AppendConversation("Agent", $"Request send failed for {DisplayAction(next.Command)}:\n{result.Message}");
                    _statusText.Text = "Request stopped: send failed.";
                    return;
                }

                AppendConversation("Agent", $"Sent {DisplayAction(next.Command)}. {next.Message}");
                await Task.Delay(next.DelayMs, token);
            }

            AppendConversation("Agent", $"Request stopped after {request.MaxSteps} steps. Type `teach <command> <note>` if the next command is obvious from here.");
            _statusText.Text = "Request step limit reached.";
        }
        catch (OperationCanceledException)
        {
            AppendConversation("Agent", "Request stopped by user.");
            _statusText.Text = "Request stopped.";
        }
        catch (Exception ex)
        {
            AppendConversation("Agent", $"Request failed:\n{ex.Message}");
            _statusText.Text = "Request failed.";
        }
        finally
        {
            _automationCts?.Dispose();
            _automationCts = null;
            SetAutomationControls(running: false);
            SafeRefreshContext("Could not refresh the live game context");
        }
    }

    private async Task RunCopilotSuggestionAsync(int stepLimit)
    {
        if (_automationCts != null)
            return;

        _automationCts = new CancellationTokenSource();
        SetAutomationControls(running: true);
        CancellationToken token = _automationCts.Token;
        try
        {
            AppendConversation("Agent", $"Running deterministic copilot suggestion: up to {stepLimit} request step(s).");
            for (int step = 1; step <= stepLimit; step++)
            {
                token.ThrowIfCancellationRequested();
                bool continued = await ExecuteAutomationStepAsync(step, token);
                if (!continued)
                    break;

                if (step < stepLimit)
                    await Task.Delay(850, token);
            }
        }
        catch (OperationCanceledException)
        {
            AppendConversation("Agent", "Request stopped by user.");
            _statusText.Text = "Request stopped.";
        }
        finally
        {
            _automationCts?.Dispose();
            _automationCts = null;
            SetAutomationControls(running: false);
            SafeRefreshContext("Could not refresh the live game context");
        }
    }

    private async Task<bool> ExecuteAutomationStepAsync(int step, CancellationToken token)
    {
        GameAgentContextSnapshot context;
        try
        {
            context = _getContext();
            _contextBox.Text = BuildContextText(context);
        }
        catch (Exception ex)
        {
            AppendConversation("Agent", $"Request runner stopped: could not load context:\n{ex.Message}");
            _statusText.Text = "Request stopped: context unavailable.";
            return false;
        }

        GameAgentCopilotRecommendation recommendation = context.CopilotRecommendation;
        GameAgentCopilotValidation automationValidation = GameAgentCopilot.ValidateForAutomationLab(recommendation);
        if (!automationValidation.AutoSendAllowed)
        {
            AppendConversation("Agent", BuildAutomationBlockedReply(context, automationValidation));
            _statusText.Text = "Request stopped: action blocked.";
            return false;
        }

        string action = recommendation.Proposal.Action.Trim();
        bool appendEnter = ShouldAppendEnterForAutomation(action);
        _statusText.Text = $"Request step {step}: sending {DisplayAction(action)} at {recommendation.Prompt}.";
        MtcRpcActionResult result = await _sendCommandAsync(action, appendEnter);
        token.ThrowIfCancellationRequested();

        if (!result.Success)
        {
            AppendConversation("Agent", $"Request runner send failed for {DisplayAction(action)}:\n{result.Message}");
            _statusText.Text = "Request stopped: send failed.";
            return false;
        }

        AppendConversation(
            "Agent",
            $"Request step {step} sent {DisplayAction(action)} at {recommendation.Prompt}.\nReason: {recommendation.Proposal.Reason}");
        await Task.Delay(350, token);
        SafeRefreshContext("Could not refresh the live game context");
        return true;
    }

    private void StopAutomation()
    {
        _automationCts?.Cancel();
    }

    private void SetAutomationControls(bool running)
    {
        _autoStepButton.IsEnabled = !running;
        _autoRunButton.IsEnabled = !running;
        _stopAutomationButton.IsVisible = running;
    }

    private bool TryHandleTeachCommand(string prompt, GameAgentContextSnapshot context)
    {
        string trimmed = prompt.Trim();
        if (!trimmed.StartsWith("teach ", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("stuck ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string payload = trimmed[(trimmed.IndexOf(' ') + 1)..].Trim();
        if (string.IsNullOrWhiteSpace(payload))
        {
            AppendConversation("Agent", "Teach syntax: teach <correct command> [note]");
            return true;
        }

        string action;
        string note;
        int separator = payload.IndexOf(' ');
        if (separator < 0)
        {
            action = payload;
            note = string.Empty;
        }
        else
        {
            action = payload[..separator].Trim();
            note = payload[(separator + 1)..].Trim();
        }

        try
        {
            string path = GameAgentRuntime.ExportCorrectionSample(
                context,
                context.CopilotRecommendation,
                action,
                note);
            AppendConversation("Agent", $"Saved correction sample for action {DisplayAction(action)}:\n{path}");
            _statusText.Text = "Correction sample saved.";
            SafeRefreshContext("Could not refresh the live game context");
        }
        catch (Exception ex)
        {
            AppendConversation("Agent", $"Could not save correction sample:\n{ex.Message}");
            _statusText.Text = "Correction sample failed.";
        }

        return true;
    }

    private static string BuildAutomationBlockedReply(GameAgentContextSnapshot context, GameAgentCopilotValidation validation)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Request runner stopped.");
        sb.AppendLine($"Prompt: {Display(context.CopilotRecommendation.Prompt)}");
        sb.AppendLine($"Proposed action: {DisplayAction(context.CopilotRecommendation.Proposal.Action)}");
        foreach (string reason in validation.Reasons.Take(6))
            sb.Append("- ").AppendLine(reason);
        sb.AppendLine("To turn this into training data, type: teach <correct command> <why>");
        return sb.ToString().TrimEnd();
    }

    private static bool ShouldAppendEnterForAutomation(string action)
        => action.Length > 1;

    private static string DisplayAction(string? action)
        => string.IsNullOrWhiteSpace(action) ? "-" : $"'{action.Trim()}'";

    private static bool TryParseActionRequest(string prompt, out GameAgentActionRequest? request)
    {
        request = null;
        string text = prompt.Trim();
        string lower = text.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(text) || LooksAdvisory(lower))
            return false;

        Match moveMatch = Regex.Match(
            lower,
            @"\b(?:go|move|warp|travel|fly|head|navigate)\s+(?:to\s+)?(?:sector\s+)?(?<sector>\d{1,6})\b",
            RegexOptions.CultureInvariant);
        Match botMoveMatch = Regex.Match(
            lower,
            @"\b(?<mode>twarp|t-warp|transwarp|mow|bot\s+t|bot\s+m)\b.*?(?:sector\s+)?(?<sector>\d{1,6})\b",
            RegexOptions.CultureInvariant);
        if (botMoveMatch.Success && int.TryParse(botMoveMatch.Groups["sector"].Value, out int botSector) && botSector > 0)
        {
            string mode = botMoveMatch.Groups["mode"].Value.Replace(" ", string.Empty);
            string botCommand = mode.Contains("m", StringComparison.OrdinalIgnoreCase) && !mode.Contains("trans", StringComparison.OrdinalIgnoreCase)
                ? "m"
                : "t";
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.MoveToSector,
                TargetSector = botSector,
                BotMovementCommand = botCommand,
                Description = botCommand == "m"
                    ? $"mow to sector {botSector} using native Mombot"
                    : $"twarp to sector {botSector} using native Mombot",
                MaxSteps = 24,
            };
            return true;
        }

        if (!moveMatch.Success)
        {
            moveMatch = Regex.Match(
                lower,
                @"\bsector\s+(?<sector>\d{1,6})\b",
                RegexOptions.CultureInvariant);
        }
        if (moveMatch.Success && int.TryParse(moveMatch.Groups["sector"].Value, out int sector) && sector > 0)
        {
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.MoveToSector,
                TargetSector = sector,
                Description = $"move to sector {sector}",
                MaxSteps = 24,
            };
            return true;
        }

        Match rawMatch = Regex.Match(
            text,
            @"^\s*(?:send|type|enter)\s+(?<command>.+?)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (rawMatch.Success)
        {
            string command = rawMatch.Groups["command"].Value.Trim().Trim('\'', '"');
            if (!string.IsNullOrWhiteSpace(command))
            {
                request = new GameAgentActionRequest
                {
                    Kind = GameAgentActionRequestKind.RawCommand,
                    RawCommand = command,
                    Description = $"send raw command {DisplayAction(command)}",
                    MaxSteps = 1,
                };
                return true;
            }
        }

        if (ContainsActionVerb(lower) && lower.Contains("find", StringComparison.Ordinal) &&
            (lower.Contains("enemy", StringComparison.Ordinal) ||
             lower.Contains("ship", StringComparison.Ordinal) ||
             lower.Contains("trader", StringComparison.Ordinal) ||
             lower.Contains("player", StringComparison.Ordinal)))
        {
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.FindEnemyShip,
                Description = "find an enemy ship or visible trader contact",
                MaxSteps = 48,
            };
            return true;
        }

        if (ContainsActionVerb(lower) && lower.Contains("holo", StringComparison.Ordinal))
        {
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.HoloScan,
                Description = "run a holo scan",
                MaxSteps = 4,
            };
            return true;
        }

        if (ContainsActionVerb(lower) && lower.Contains("density", StringComparison.Ordinal))
        {
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.DensityScan,
                Description = "run a density scan",
                MaxSteps = 4,
            };
            return true;
        }

        if (ContainsActionVerb(lower) && (lower.Contains("quick", StringComparison.Ordinal) || lower.Contains("stats", StringComparison.Ordinal)))
        {
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.QuickStats,
                Description = "refresh quick stats",
                MaxSteps = 1,
            };
            return true;
        }

        if (ContainsActionVerb(lower) && lower.Contains("redisplay", StringComparison.Ordinal))
        {
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.Redisplay,
                Description = "redisplay current sector",
                MaxSteps = 1,
            };
            return true;
        }

        if (ContainsActionVerb(lower) && Regex.IsMatch(lower, @"\bport\b|\bdock\b", RegexOptions.CultureInvariant))
        {
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.Port,
                Description = "enter the port menu",
                MaxSteps = 3,
            };
            return true;
        }

        if (ContainsActionVerb(lower) && Regex.IsMatch(lower, @"\bland\b|\bplanet\b", RegexOptions.CultureInvariant))
        {
            request = new GameAgentActionRequest
            {
                Kind = GameAgentActionRequestKind.Land,
                Description = "try to land on a planet",
                MaxSteps = 3,
            };
            return true;
        }

        return false;
    }

    private static bool LooksAdvisory(string lower)
        => lower.Contains("tell me how", StringComparison.Ordinal) ||
           lower.Contains("how do i", StringComparison.Ordinal) ||
           lower.Contains("how should", StringComparison.Ordinal) ||
           lower.Contains("what should", StringComparison.Ordinal) ||
           lower.Contains("recommend", StringComparison.Ordinal) ||
           lower.Contains("advice", StringComparison.Ordinal) ||
           lower.Contains("explain", StringComparison.Ordinal) ||
           lower.StartsWith("how ", StringComparison.Ordinal) ||
           lower.StartsWith("what ", StringComparison.Ordinal) ||
           lower.StartsWith("why ", StringComparison.Ordinal);

    private static bool ContainsActionVerb(string lower)
        => Regex.IsMatch(lower, @"\b(go|run|do|execute|start|begin|move|scan|find|hunt|search|port|dock|land|send|type|enter|refresh|show)\b", RegexOptions.CultureInvariant);

    private static GameAgentRequestStep PlanNextRequestStep(GameAgentActionRequest request, GameAgentContextSnapshot context, int step)
    {
        string prompt = context.CopilotRecommendation.Prompt;
        string rawPrompt = context.CopilotRecommendation.PromptRaw;

        return request.Kind switch
        {
            GameAgentActionRequestKind.MoveToSector => PlanMoveToSector(request, context, prompt, rawPrompt),
            GameAgentActionRequestKind.FindEnemyShip => PlanFindEnemyShip(request, context, prompt, rawPrompt, step),
            GameAgentActionRequestKind.HoloScan => PlanScan(prompt, "H"),
            GameAgentActionRequestKind.DensityScan => PlanScan(prompt, "D"),
            GameAgentActionRequestKind.QuickStats => PromptCommand(prompt, "/", "Refreshing quick stats."),
            GameAgentActionRequestKind.Redisplay => PromptCommand(prompt, "D", "Redisplaying current sector."),
            GameAgentActionRequestKind.Port => PromptCommand(prompt, "P", "Entering the port menu."),
            GameAgentActionRequestKind.Land => PromptCommand(prompt, "L", "Trying to land on a planet."),
            GameAgentActionRequestKind.RawCommand => new GameAgentRequestStep
            {
                Command = request.RawCommand,
                AppendEnter = request.RawCommand.Length > 1,
                Message = "Sending exactly what you requested.",
            },
            _ => GameAgentRequestStep.Block("I do not know how to execute that request yet."),
        };
    }

    private static GameAgentRequestStep PlanMoveToSector(GameAgentActionRequest request, GameAgentContextSnapshot context, string prompt, string rawPrompt)
    {
        if (request.TargetSector > 0 && context.CurrentSector == request.TargetSector)
            return GameAgentRequestStep.Done($"Arrived in sector {request.TargetSector}.");

        if (!string.IsNullOrWhiteSpace(request.BotMovementCommand) && prompt != "SpecialConfirmation")
        {
            if (!context.Bot.NativeMombotRunning)
                return GameAgentRequestStep.Block("Native MTC Mombot is not active, so I cannot run the requested bot movement command.");
            if (!context.Bot.AcceptsSelfCommands)
                return GameAgentRequestStep.Block("Native MTC Mombot is active but not accepting local/self commands.");

            return new GameAgentRequestStep
            {
                Command = $"{request.BotMovementCommand} {request.TargetSector}",
                UseMombot = true,
                Message = request.BotMovementCommand == "m"
                    ? $"Running native Mombot mow to sector {request.TargetSector}."
                    : $"Running native Mombot twarp to sector {request.TargetSector}.",
                DelayMs = 1500,
            };
        }

        if (prompt == "Command")
        {
            return new GameAgentRequestStep
            {
                Command = request.TargetSector.ToString(),
                AppendEnter = true,
                Message = $"Requesting movement to sector {request.TargetSector}.",
                DelayMs = 1100,
            };
        }

        if (prompt == "SpecialConfirmation")
        {
            string lower = rawPrompt.ToLowerInvariant();
            if (lower.Contains("make this jump blind", StringComparison.Ordinal) ||
                lower.Contains("jump blind", StringComparison.Ordinal))
            {
                return new GameAgentRequestStep
                {
                    Command = "N",
                    Message = "Declining blind TransWarp jump to protect the ship.",
                    DelayMs = 900,
                };
            }

            if (lower.Contains("abort", StringComparison.Ordinal))
            {
                return new GameAgentRequestStep
                {
                    Command = "N",
                    Message = "Declining abort prompt to continue the requested movement.",
                    DelayMs = 900,
                };
            }

            return new GameAgentRequestStep
            {
                Command = "Y",
                Message = "Accepting movement confirmation because you requested this action.",
                DelayMs = 1200,
            };
        }

        if (prompt is "Computer" or "Planet" or "Citadel" or "Port" or "ScanChoice")
        {
            return new GameAgentRequestStep
            {
                Command = "Q",
                Message = $"Leaving {prompt} so the movement request can continue from Command.",
                DelayMs = 700,
            };
        }

        return GameAgentRequestStep.Block($"I cannot continue movement from prompt '{Display(prompt)}' yet.");
    }

    private static GameAgentRequestStep PlanFindEnemyShip(GameAgentActionRequest request, GameAgentContextSnapshot context, string prompt, string rawPrompt, int step)
    {
        if (context.CurrentSectorDetails != null && HasVisibleContact(context.CurrentSectorDetails))
        {
            return GameAgentRequestStep.Done($"Visible contact found in current sector {context.CurrentSector}: {DescribeContacts(context.CurrentSectorDetails)}");
        }

        GameAgentSectorSnapshot? contactSector = context.AdjacentSectors.FirstOrDefault(HasVisibleContact);
        if (contactSector != null)
        {
            request.TargetSector = contactSector.Number;
            return new GameAgentRequestStep
            {
                Command = contactSector.Number.ToString(),
                AppendEnter = true,
                Message = $"Moving toward visible contact in adjacent sector {contactSector.Number}: {DescribeContacts(contactSector)}",
                DelayMs = 1200,
            };
        }

        if (prompt == "Command")
        {
            GameAgentSectorSnapshot? candidate = ChooseExplorationSector(context);
            if (step <= 2 || step % 4 == 1 || candidate == null)
            {
                return new GameAgentRequestStep
                {
                    Command = "S",
                    Message = "Opening long-range scan to look for visible ships or trader contacts.",
                    DelayMs = 500,
                };
            }

            return new GameAgentRequestStep
            {
                Command = candidate.Number.ToString(),
                AppendEnter = true,
                Message = $"No contact is visible yet; exploring adjacent sector {candidate.Number}.",
                DelayMs = 1200,
            };
        }

        if (prompt == "ScanChoice")
        {
            return new GameAgentRequestStep
            {
                Command = "H",
                Message = "Running holo scan so adjacent sectors include object-level contacts.",
                DelayMs = 1400,
            };
        }

        if (prompt == "SpecialConfirmation")
        {
            if (rawPrompt.Contains("make this jump blind", StringComparison.OrdinalIgnoreCase) ||
                rawPrompt.Contains("jump blind", StringComparison.OrdinalIgnoreCase))
            {
                return new GameAgentRequestStep
                {
                    Command = "N",
                    Message = "Declining blind TransWarp jump to protect the ship.",
                    DelayMs = 900,
                };
            }

            return new GameAgentRequestStep
            {
                Command = rawPrompt.Contains("abort", StringComparison.OrdinalIgnoreCase) ? "N" : "Y",
                Message = "Answering confirmation to continue the requested search.",
                DelayMs = 1000,
            };
        }

        if (prompt is "Computer" or "Planet" or "Citadel" or "Port")
        {
            return new GameAgentRequestStep
            {
                Command = "Q",
                Message = $"Leaving {prompt} so the search can continue from Command.",
                DelayMs = 700,
            };
        }

        return GameAgentRequestStep.Block($"I cannot continue the search from prompt '{Display(prompt)}' yet.");
    }

    private static GameAgentRequestStep PlanScan(string prompt, string scanType)
    {
        if (prompt == "Command")
        {
            return new GameAgentRequestStep
            {
                Command = "S",
                Message = "Opening long-range scan.",
                DelayMs = 500,
            };
        }
        if (prompt == "ScanChoice")
        {
            return new GameAgentRequestStep
            {
                Command = scanType,
                Message = scanType == "H" ? "Running holo scan." : "Running density scan.",
                DelayMs = 1400,
            };
        }

        return GameAgentRequestStep.Block($"Scan request needs Command or ScanChoice prompt; current prompt is '{Display(prompt)}'.");
    }

    private static GameAgentRequestStep PromptCommand(string prompt, string command, string message)
        => prompt == "Command"
            ? new GameAgentRequestStep { Command = command, Message = message, DelayMs = 800 }
            : GameAgentRequestStep.Block($"That request needs the Command prompt; current prompt is '{Display(prompt)}'.");

    private static bool HasVisibleContact(GameAgentSectorSnapshot sector)
        => sector.Traders.Count > 0 || sector.Ships.Count > 0;

    private static string DescribeContacts(GameAgentSectorSnapshot sector)
    {
        var contacts = new List<string>();
        contacts.AddRange(sector.Traders.Select(trader => "trader " + trader));
        contacts.AddRange(sector.Ships.Select(ship => "ship " + ship));
        return contacts.Count == 0 ? "none" : string.Join("; ", contacts.Take(6));
    }

    private static GameAgentSectorSnapshot? ChooseExplorationSector(GameAgentContextSnapshot context)
        => context.AdjacentSectors
            .Where(sector => sector.Number > 0 && sector.Number != context.CurrentSector)
            .OrderBy(sector => sector.NavHaz)
            .ThenBy(sector => string.Equals(sector.Explored, "No", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(sector => sector.Number)
            .FirstOrDefault();

    private static TextBox BuildReadOnlyBox(string watermark)
        => new()
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Watermark = watermark,
            Background = new SolidColorBrush(Color.FromRgb(0x03, 0x1d, 0x26)),
            Foreground = Brushes.Gainsboro,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x12, 0x5e, 0x70)),
            Padding = new Thickness(8),
        };

    private static Button AssistantButton(string label, bool primary = false)
        => new()
        {
            Content = label, Height = 30, Padding = new Thickness(8, 3),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(0x0d, 0x2c, 0x35)),
            BorderBrush = primary ? Brushes.Teal : new SolidColorBrush(Color.FromRgb(0x24, 0x4b, 0x58)),
            Foreground = Brushes.Gainsboro, BorderThickness = new Thickness(1),
        };

    private static T WithControlMargin<T>(T control) where T : Control
    {
        control.Margin = new Thickness(0, 0, 8, 6);
        return control;
    }

    private static Control WrapPanel(string title, Control child)
        => new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x0b, 0x26, 0x30)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x1b, 0x82, 0x95)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
            Child = new DockPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xd4, 0xc9)),
                        FontSize = 16,
                        FontWeight = FontWeight.SemiBold,
                        Margin = new Thickness(0, 0, 0, 8),
                    }.WithDock(Dock.Top),
                    child,
                }
            }
        };

    private static string BuildWelcomeMessage() => "";

    private void AppendConversation(string speaker, string message)
    {
        if (speaker is "You" or "Assistant" or "Log" or "Mombot")
            _conversation.AddTurn(speaker, message);
        string existing = _conversationBox.Text ?? string.Empty;
        _conversationBox.Text = existing + $"{speaker}:\n{message.Trim()}\n\n";
        _conversationBox.CaretIndex = _conversationBox.Text.Length;
    }

    internal static string BuildLocalObserverReply(string prompt, GameAgentContextSnapshot context)
    {
        string normalized = prompt.Trim().ToLowerInvariant();
        if (normalized.Contains("status", StringComparison.Ordinal) ||
            normalized.Contains("context", StringComparison.Ordinal) ||
            normalized.Contains("where am i", StringComparison.Ordinal))
        {
            return BuildStatusReply(context);
        }

        if (normalized.Contains("what happened", StringComparison.Ordinal) ||
            normalized.Contains("recent", StringComparison.Ordinal) ||
            normalized.Contains("last", StringComparison.Ordinal))
        {
            return BuildRecentEventsReply(context);
        }

        if (normalized.Contains("log", StringComparison.Ordinal) ||
            normalized.Contains("train", StringComparison.Ordinal) ||
            normalized.Contains("replay", StringComparison.Ordinal))
        {
            return $"Training events are being written as JSONL here:\n{context.EventLogPath}\n\nThat file can be replayed later into a model or test harness.";
        }

        if (normalized.Contains("risk", StringComparison.Ordinal) ||
            normalized.Contains("danger", StringComparison.Ordinal) ||
            normalized.Contains("safe", StringComparison.Ordinal))
        {
            return BuildRiskReply(context);
        }

        if (normalized.Contains("recommend", StringComparison.Ordinal) ||
            normalized.Contains("copilot", StringComparison.Ordinal) ||
            normalized.Contains("next action", StringComparison.Ordinal) ||
            normalized.Contains("what should i do", StringComparison.Ordinal))
        {
            return BuildCopilotReply(context);
        }

        if (normalized.Contains("tool", StringComparison.Ordinal) ||
            normalized.Contains("command", StringComparison.Ordinal) ||
            normalized.Contains("script", StringComparison.Ordinal))
        {
            return BuildToolReply(context);
        }

        return "No matching answer from the local observer. Select a language model for general questions and Mombot task planning.";
    }

    private static string BuildCopilotReply(GameAgentContextSnapshot context)
    {
        GameAgentCopilotRecommendation recommendation = context.CopilotRecommendation;
        GameAgentCopilotProposal proposal = recommendation.Proposal;
        if (string.IsNullOrWhiteSpace(proposal.Action))
            return $"Copilot prompt: {Display(recommendation.Prompt)}\nNo legal next action is known for this prompt.";

        var sb = new StringBuilder();
        sb.AppendLine($"Copilot prompt: {Display(recommendation.Prompt)}");
        if (recommendation.Sector > 0)
            sb.AppendLine($"Sector: {recommendation.Sector}");
        sb.AppendLine($"Recommended action: {proposal.Action}");
        sb.AppendLine($"Reason: {proposal.Reason}");
        sb.AppendLine($"Expected prompt: {Display(proposal.ExpectedPrompt)}");
        sb.AppendLine($"Risk: {proposal.Risk}   Confidence: {proposal.Confidence:0.00}");
        sb.AppendLine($"Validation: {recommendation.Validation.Status}");
        foreach (string reason in recommendation.Validation.Reasons.Take(4))
            sb.Append("- ").AppendLine(reason);
        sb.AppendLine("Say the action plainly if you want me to execute it.");
        return sb.ToString().TrimEnd();
    }

    private static string BuildStatusReply(GameAgentContextSnapshot context)
        => $"Game: {context.GameName}\n" +
           $"Connected: {(context.Connected ? "yes" : "no")}\n" +
           $"Server: {context.Host}:{context.Port}\n" +
           $"Trader: {Display(context.TraderName)}   Corp: {(context.Corp > 0 ? context.Corp.ToString() : "-")}\n" +
           $"Sector: {Display(context.CurrentSector)}   Prompt: {Display(context.CurrentPrompt)}\n" +
           $"Credits: {context.Credits:N0}   Fighters: {context.Fighters:N0}   Shields: {context.Shields:N0}\n" +
           $"Holds: {context.HoldsEmpty:N0} empty / {context.HoldsTotal:N0} total";

    private static string FormatShipStatus(string field, GameAgentContextSnapshot context)
    {
        if (!context.Connected)
            return "Connect to this game to check your ship's current status.";
        if (context.CurrentSector <= 0)
            return "I’m waiting for the game to report your ship's current status.";
        return field switch
        {
            "sector" => $"You are in sector {context.CurrentSector}.",
            "prompt" => string.IsNullOrEmpty(context.CurrentPrompt) ? "The game prompt has not been detected yet."
                : $"You are at the {context.CurrentPrompt} prompt.",
            "credits" => $"You have {context.Credits:N0} credits.",
            "fighters" => $"Your ship has {context.Fighters:N0} fighters.",
            "shields" => $"Your ship has {context.Shields:N0} shields.",
            "holds" => $"You have {context.HoldsEmpty:N0} empty cargo holds out of {context.HoldsTotal:N0}.",
            _ => BuildStatusReply(context),
        };
    }

    private static string BuildRecentEventsReply(GameAgentContextSnapshot context)
    {
        var events = context.RecentEvents
            .Where(evt => evt.Kind is GameAgentEventKind.ServerLine or GameAgentEventKind.ServerPrompt or GameAgentEventKind.CurrentSectorChanged or GameAgentEventKind.ShipStatus)
            .TakeLast(18)
            .ToArray();

        if (events.Length == 0)
            return "I do not have recent gameplay events yet.";

        var sb = new StringBuilder();
        sb.AppendLine("Recent gameplay events:");
        foreach (GameAgentEvent evt in events)
        {
            string text = string.IsNullOrWhiteSpace(evt.PlainText)
                ? evt.Kind.ToString()
                : evt.PlainText.Trim();
            if (text.Length > 140)
                text = text[..140] + "...";
            sb.Append(evt.Timestamp.ToLocalTime().ToString("HH:mm:ss"))
              .Append(" [")
              .Append(evt.Kind)
              .Append("] ")
              .AppendLine(text);
        }

        return sb.ToString().TrimEnd();
    }

    private static string BuildRiskReply(GameAgentContextSnapshot context)
    {
        bool lowShields = context.Shields > 0 && context.Shields < 100;
        bool lowFighters = context.Fighters > 0 && context.Fighters < 100;
        bool notConnected = !context.Connected;

        if (!lowShields && !lowFighters && !notConnected)
        {
            if (context.Hazards.Count == 0)
                return "I do not see an obvious risk from the current sidebar state or compact sector snapshot. This is still a shallow check; deeper risk detection will come from event classifiers.";

            return "Local signals to consider:\n" + string.Join("\n", context.Hazards.Select(hazard => "- " + hazard));
        }

        var sb = new StringBuilder("Potential risks:\n");
        if (notConnected)
            sb.AppendLine("- The client is not connected.");
        if (lowShields)
            sb.AppendLine($"- Shields look low: {context.Shields:N0}.");
        if (lowFighters)
            sb.AppendLine($"- Fighters look low: {context.Fighters:N0}.");
        foreach (string hazard in context.Hazards.Take(8))
            sb.Append("- ").AppendLine(hazard);
        return sb.ToString().TrimEnd();
    }

    private static string BuildToolReply(GameAgentContextSnapshot context)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Available observer tools:");
        foreach (GameAgentToolDescriptor tool in GameAgentToolRegistry.DescribeTools())
        {
            sb.Append("- ")
              .Append(tool.Name)
              .Append(tool.CanExecuteGameCommand ? " [action]" : " [observer]")
              .Append(tool.RequiresApproval ? " [approval]" : string.Empty)
              .Append(": ")
              .AppendLine(tool.Description);
        }

        sb.AppendLine();
        sb.AppendLine(GameAgentToolRegistry.ObserveContext(context).Message);
        sb.AppendLine("Action requests typed in chat execute through the Game Agent request runner.");
        return sb.ToString().TrimEnd();
    }

    private static string BuildContextText(GameAgentContextSnapshot context)
    {
        var sb = new StringBuilder();
        sb.AppendLine(BuildStatusReply(context));
        sb.AppendLine();
        AppendBotSnapshot(sb, context);
        AppendScriptSnapshot(sb, context);
        AppendOnlinePlayers(sb, context);
        AppendPromptHistory(sb, context);
        AppendHazards(sb, context);
        AppendSectorSnapshot(sb, "Current sector", context.CurrentSectorDetails);
        if (context.AdjacentSectors.Count > 0)
        {
            sb.AppendLine("Adjacent sectors:");
            foreach (GameAgentSectorSnapshot sector in context.AdjacentSectors)
                sb.Append("  ").AppendLine(FormatSectorOneLine(sector));
            sb.AppendLine();
        }
        sb.AppendLine("Agent tools:");
        foreach (GameAgentToolDescriptor tool in GameAgentToolRegistry.DescribeTools())
            sb.Append("  ").Append(tool.Name).Append(tool.CanExecuteGameCommand ? " (action)" : string.Empty).AppendLine();
        sb.AppendLine();
        sb.AppendLine("Copilot recommendation:");
        sb.Append("  ").Append(context.CopilotRecommendation.Proposal.Action)
          .Append(" at ").Append(context.CopilotRecommendation.Prompt)
          .Append(" - ").AppendLine(context.CopilotRecommendation.Proposal.Reason);
        sb.AppendLine();
        sb.AppendLine("Event log:");
        sb.AppendLine(string.IsNullOrWhiteSpace(context.EventLogPath) ? "(not created yet)" : context.EventLogPath);
        sb.AppendLine();
        sb.AppendLine("Recent events:");
        foreach (GameAgentEvent evt in context.RecentEvents.TakeLast(24))
        {
            string text = string.IsNullOrWhiteSpace(evt.PlainText) ? evt.Kind.ToString() : evt.PlainText.Trim();
            if (text.Length > 95)
                text = text[..95] + "...";
            sb.Append(evt.Timestamp.ToLocalTime().ToString("HH:mm:ss"))
              .Append(' ')
              .Append(evt.Kind)
              .Append(" | ")
              .AppendLine(text);
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendBotSnapshot(StringBuilder sb, GameAgentContextSnapshot context)
    {
        GameAgentBotSnapshot bot = context.Bot;
        if (!bot.NativeMombotRunning && string.IsNullOrWhiteSpace(bot.ExternalBotName))
            return;

        sb.AppendLine("Bot:");
        if (bot.NativeMombotRunning)
        {
            sb.Append("  Native Mombot");
            if (!string.IsNullOrWhiteSpace(bot.BotName))
                sb.Append(" ").Append(bot.BotName);
            if (!string.IsNullOrWhiteSpace(bot.Mode))
                sb.Append(" mode=").Append(bot.Mode);
            if (!string.IsNullOrWhiteSpace(bot.LastLoadedModule))
                sb.Append(" module=").Append(bot.LastLoadedModule);
            sb.Append(bot.WatcherAttached ? " watcher=attached" : " watcher=off");
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(bot.ExternalBotName))
            sb.Append("  External bot: ").AppendLine(bot.ExternalBotName);
        sb.AppendLine();
    }

    private static void AppendScriptSnapshot(StringBuilder sb, GameAgentContextSnapshot context)
    {
        if (context.RunningScripts.Count == 0)
            return;

        sb.AppendLine("Running scripts:");
        foreach (GameAgentRunningScriptSnapshot script in context.RunningScripts.Take(12))
        {
            sb.Append("  #").Append(script.Id).Append(' ').Append(script.Name);
            if (script.IsBot)
                sb.Append(" [bot]");
            if (script.IsSystemScript)
                sb.Append(" [system]");
            if (script.Paused)
                sb.Append(" [paused]");
            sb.AppendLine();
        }
        sb.AppendLine();
    }

    private static void AppendOnlinePlayers(StringBuilder sb, GameAgentContextSnapshot context)
    {
        if (context.OnlinePlayers.Count == 0)
            return;

        sb.Append("Online: ").AppendLine(string.Join(", ", context.OnlinePlayers.Take(20)));
        sb.AppendLine();
    }

    private static void AppendPromptHistory(StringBuilder sb, GameAgentContextSnapshot context)
    {
        if (context.RecentPrompts.Count == 0)
            return;

        sb.Append("Recent prompts: ").AppendLine(string.Join(" -> ", context.RecentPrompts));
        sb.AppendLine();
    }

    private static void AppendHazards(StringBuilder sb, GameAgentContextSnapshot context)
    {
        if (context.Hazards.Count == 0)
            return;

        sb.AppendLine("Local signals:");
        foreach (string hazard in context.Hazards.Take(10))
            sb.Append("  ").AppendLine(hazard);
        sb.AppendLine();
    }

    private static void AppendSectorSnapshot(StringBuilder sb, string label, GameAgentSectorSnapshot? sector)
    {
        if (sector == null)
            return;

        sb.Append(label).Append(": ").AppendLine(FormatSectorOneLine(sector));
        if (sector.Traders.Count > 0)
            sb.Append("  Traders: ").AppendLine(string.Join("; ", sector.Traders));
        if (sector.Ships.Count > 0)
            sb.Append("  Ships: ").AppendLine(string.Join("; ", sector.Ships));
        if (sector.Planets.Count > 0)
            sb.Append("  Planets: ").AppendLine(string.Join("; ", sector.Planets));
        sb.AppendLine();
    }

    private static string FormatSectorOneLine(GameAgentSectorSnapshot sector)
    {
        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(sector.Port))
            details.Add("port " + sector.Port);
        if (!string.IsNullOrWhiteSpace(sector.Fighters))
            details.Add("figs " + sector.Fighters);
        if (!string.IsNullOrWhiteSpace(sector.ArmidMines))
            details.Add("armids " + sector.ArmidMines);
        if (!string.IsNullOrWhiteSpace(sector.LimpetMines))
            details.Add("limpets " + sector.LimpetMines);
        if (sector.NavHaz > 0)
            details.Add($"haz {sector.NavHaz}%");
        if (sector.Anomaly)
            details.Add("anom");

        string suffix = details.Count > 0 ? " | " + string.Join(", ", details) : string.Empty;
        return $"{sector.Number} [{sector.Explored}] -> {string.Join(" ", sector.WarpsOut)}{suffix}";
    }

    private static string Display(string? value)
        => string.IsNullOrWhiteSpace(value) ? "-" : value.Trim();

    private static string Display(int value)
        => value > 0 ? value.ToString() : "-";
}
