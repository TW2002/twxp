using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MTC;

if (args is ["--merchant-sales", var logPath])
{
    using var reader = File.OpenText(logPath);
    var count = GameAgentSales.CountPlanetarySales(reader, CancellationToken.None);
    Console.WriteLine($"Sales: {count.Sales}. Distinct ports: {count.Sectors}. Unknown sector: {count.UnknownSector}. " +
        $"Planet Merchant sales: {count.MerchantSales} across {count.MerchantStarts} starts.");
    return;
}

if (args is ["--log-tools"])
{
    await AssistantLogToolTests.RunAsync();
    return;
}

if (args is ["--log-visit-regression", var logDirectory])
{
    await AssistantLogToolTests.CheckNovemberVisitsAsync(logDirectory);
    return;
}

if (args is ["--log-followup-regression", var followUpLogDirectory, var followUpPort])
{
    await AssistantLogToolTests.CheckNovemberVisitsAsync(followUpLogDirectory,
        int.Parse(followUpPort, System.Globalization.CultureInfo.InvariantCulture));
    return;
}

if (args is ["--assistant-http", var programDirectory, var game, var portText])
{
    AppPaths.SetConfiguredProgramDir(programDirectory);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    string answer = await TwxdbAssistantService.QueryAsync(game, "How many recorded ports are there?",
        timeout.Token, port: int.Parse(portText, System.Globalization.CultureInfo.InvariantCulture));
    if (answer != "The saved database has 1 recorded port.")
        throw new Exception($"Unexpected HTTP answer for {game}: {answer}");
    Console.WriteLine($"PASS: {game} answered over the shared TWXDB HTTP service.");
    return;
}

// Headless UI regressions with temporary profiles and no game socket.
AppBuilder.Configure<AssistantTestApp>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
if (args is ["--everyday", var launcher, var xdbDirectory])
{
    AssistantEverydayTests.Run(launcher, xdbDirectory);
    return;
}
if (args is ["--rpc-routing"])
{
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    Exception? failure = null;
    bool finished = false;
    Dispatcher.UIThread.Post(async () =>
    {
        try { await CheckRpcRouting(); }
        catch (Exception ex) { failure = ex; }
        finally { finished = true; stop.Cancel(); }
    });
    Dispatcher.UIThread.MainLoop(stop.Token);
    if (failure != null) throw failure;
    if (!finished) throw new TimeoutException("Two-tab RPC routing test did not finish.");
    return;
}
RunAssistantPanelChecks();
// This console does not run a UI message loop; do not capture its context in awaits.
SynchronizationContext.SetSynchronizationContext(null);
var main = typeof(MainWindow);
var tabType = main.GetNestedType("MtcTabPrototype", BindingFlags.NonPublic)!;
var tab = RuntimeHelpers.GetUninitializedObject(tabType);
var agentType = main.Assembly.GetType("MTC.GameAgentRuntime")!;
var agent = Activator.CreateInstance(agentType, nonPublic: true)!;
tabType.GetProperty("GameAgent")!.SetValue(tab, agent);
var windowType = main.Assembly.GetType("MTC.GameAgentWindow")!;
var window = (UserControl)RuntimeHelpers.GetUninitializedObject(windowType);
tabType.GetProperty("GameAgentWindow")!.SetValue(tab, window);
var gate = main.GetMethod("IsGameAgentWindowActive", BindingFlags.NonPublic | BindingFlags.Static)!;

async Task Check(bool active)
{
    await Task.Run(() =>
    {
        if (Dispatcher.UIThread.CheckAccess())
            throw new Exception("Regression must run off the UI thread");
        try
        {
            _ = window.IsVisible;
            throw new Exception("The old visibility read unexpectedly succeeded");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("invalid thread")) { }
        if ((bool)gate.Invoke(null, [tab])! != active)
            throw new Exception("Observation gate lost the recorder's active state");
    });
}

try
{
    await Check(false);
    agentType.GetMethod("Activate")!.Invoke(agent, ["thread-gate-test"]);
    await Check(true);
    agentType.GetMethod("Deactivate")!.Invoke(agent, null);
    await Check(false);
    Console.WriteLine("PASS: actual MTC background observer gate tracks active/inactive lifetime without reading Avalonia visibility");
}
finally
{
    ((IDisposable)agent).Dispose();
}

static void RunAssistantPanelChecks()
{
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    Exception? failure = null;
    Dispatcher.UIThread.Post(async () =>
    {
        try { await CheckGameSelection(); }
        catch (Exception ex) { failure = ex; stop.Cancel(); return; }

        var prefs = new AppPreferences { GameAgentProvider = "local" };
        string? usedGame = null;
        int sends = 0;
        int catalogReads = 0;
        var connection = new object();
        GameAgentWindow Panel(string game) => new(
            () => new GameAgentContextSnapshot
            {
                GameName = game, Connected = true, CurrentSector = 4961, CurrentPrompt = "Citadel",
                Bot = new() { NativeMombotRunning = true, AcceptsSelfCommands = true },
            },
            (_, _) => throw new Exception("Raw console send was not authorized"),
            _ => throw new Exception("Legacy command runner was not authorized"),
            prefs, game, () => { },
            name => new GameAgentScriptInfo(name, name + ".cts", "colo s [cycles]"),
            () =>
            {
                catalogReads++;
                return [new("tsdt", "tsdt.cts", "TSDT run"), new("colo", "colo.cts", "colo s [cycles]")];
            }, () => "",
            (selected, _, _) =>
            {
                usedGame = selected.GameName;
                return Task.FromResult("DB sample for " + selected.GameName);
            },
            request =>
            {
                if (request.Context.GameName != game || request.Command != "colo s 5" ||
                    !ReferenceEquals(request.Connection, connection))
                    throw new Exception("Approval lost its game or exact command");
                sends++;
                return Task.FromResult(MtcRpcActionResult.Ok("sample submission"));
            }, () => connection);
        var left = Panel("alpha_game");
        var right = Panel("beta_game");
        var host = new ContentControl { Content = left };
        var fixture = new Window { Width = 300, Height = 410, Content = host };
        try
        {
            left.SetDocked(true);
            fixture.Show();
            await Task.Delay(60, stop.Token);
            foreach (string lookup in new[]
            {
                "Can you tell me how to run tsdt?",
                "What happened when Doom ran tsdt?",
                "tsdt",
            })
            {
                if (GameAgentWorkspace.Route(lookup).Kind != GameAgentRequestKind.Ask)
                    throw new Exception($"A question entered Mombot planning: {lookup}");
            }
            if (GameAgentWorkspace.Route("how much cash has doom made in this tsdt run so far?").Kind != GameAgentRequestKind.History)
                throw new Exception("Run progress must use the history question path.");
            Submit(left, "how much cash has doom made in this tsdt run so far?");
            await Task.Delay(60, stop.Token);
            if (catalogReads != 0 || !left.GetLogicalDescendants().OfType<TextBox>()
                .Any(box => box.IsReadOnly && box.Text?.Contains("No matching answer from the local observer") == true))
                throw new Exception("The Doom earnings question left the ordinary question path.");
            foreach (string action in new[] { "run tsdt", "execute tsdt", "Could you please run tsdt?", "Colonize these planets." })
                if (GameAgentWorkspace.Route(action).Kind != GameAgentRequestKind.Plan)
                    throw new Exception($"An explicit action missed planning: {action}");
            Submit(left, "execute tsdt");
            await Task.Delay(60, stop.Token);
            if (catalogReads != 1 || sends != 0)
                throw new Exception("An explicit action must retrieve help without executing automatically.");
            Submit(left, "/run colo s 5");
            if (sends != 0) throw new Exception("Command executed before approval");
            left.Suspend();
            host.Content = right;
            right.SetDocked(true);
            Submit(right, "in beta_game, how many of my sectors have 5 or more of my planets in them?");
            if (usedGame != "beta_game") throw new Exception("DB query was not bound to the selected game");
            var rightTranscript = right.GetLogicalDescendants().OfType<TextBox>()
                .Single(b => b.IsReadOnly && double.IsPositiveInfinity(b.MaxHeight));
            string? conversation = rightTranscript.Text;
            prefs.GameAgentProvider = "ollama";
            prefs.GameAgentOllamaPort = 15321;
            prefs.GameAgentProviderModels["ollama"] = "fixture-model";
            var gear = right.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(ToolTip.GetTip(button), "Model and live context"));
            gear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var dialog = fixture.OwnedWindows.Single(window => window.Title == "MTC Assistant Settings");
            var gearCombos = dialog.GetLogicalDescendants().OfType<ComboBox>().ToArray();
            if (!gearCombos.Any(box => box.SelectedItem is GameAgentProviderChoice { Id: "ollama" }) ||
                !gearCombos.Any(box => Equals(box.SelectedItem, "fixture-model")) ||
                !gearCombos.Any(box => Equals(box.SelectedItem, "Ask (approve commands)")) ||
                !dialog.GetLogicalDescendants().OfType<TextBox>().Any(box =>
                    box.IsReadOnly && box.Text?.Contains("beta_game", StringComparison.Ordinal) == true) ||
                rightTranscript.Text != conversation)
                throw new Exception("Assistant settings did not apply to the open conversation");
            dialog.Close();
            await CheckSharedAssistantSettings(fixture);
            host.Content = left;
            Submit(left, "/run colo s 5");
            Button run = left.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Run script"));
            fixture.UpdateLayout();
            if (!run.IsEffectivelyVisible || run.TranslatePoint(default, fixture) is not { } origin ||
                origin.Y + run.Bounds.Height > fixture.Bounds.Height)
                throw new Exception("Run approval did not fit in the deck panel");

            var outDir = Path.GetTempPath();
            using (var deck = new RenderTargetBitmap(new PixelSize(300, 410)))
            {
                deck.Render(fixture);
                deck.Save(Path.Combine(outDir, "mtc-assistant-deck.png"));
            }
            run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (sends != 1) throw new Exception("Approved script was not submitted once");
            fixture.Width = 460;
            fixture.Height = 548;
            left.SetDocked(false);
            await Task.Delay(60, stop.Token);
            using (var classic = new RenderTargetBitmap(new PixelSize(460, 548)))
            {
                classic.Render(fixture);
                classic.Save(Path.Combine(outDir, "mtc-assistant-popup.png"));
            }
            Console.WriteLine("PASS: assistant renders at 300px and 460px, preserves the game context, and waits for approval");
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            using var provider = new HttpListener();
            provider.Prefixes.Add($"http://127.0.0.1:{port}/");
            provider.Start();
            prefs.GameAgentProvider = "ollama";
            prefs.GameAgentOllamaPort = port;
            prefs.GameAgentFullAutomation = true;
            Submit(left, "Colonize this planet in speed mode for 5 cycles.");
            var modelRequest = await provider.GetContextAsync().WaitAsync(stop.Token);
            await SendModelReply(modelRequest, new
            {
                message = new
                {
                    content = """{"command":"colo","args":"s 5","targetKind":"none","targets":[],"question":null}""",
                },
            });
            while (sends != 2) await Task.Delay(10, stop.Token);
            if (run.IsEffectivelyVisible) throw new Exception("Full automation left a pending approval.");

            Submit(left, "What script helps me milk colos from Terra?");
            var helpRequest = await provider.GetContextAsync().WaitAsync(stop.Token);
            await SendModelReply(helpRequest, new
            {
                message = new
                {
                    role = "assistant", content = "",
                    tool_calls = new[] { new { function = new { name = "search_mombot_help", arguments = new { query = "colo" } } } },
                },
            });
            var toolResult = await provider.GetContextAsync().WaitAsync(stop.Token);
            using var input = new StreamReader(toolResult.Request.InputStream);
            string toolPayload = await input.ReadToEndAsync(stop.Token);
            if (!toolPayload.Contains("colo s [cycles]", StringComparison.Ordinal))
                throw new Exception("The model did not receive installed command help.");
            await SendModelReply(toolResult, new { message = new { content = "Installed colo help checked." } });
            var transcript = left.GetLogicalDescendants().OfType<TextBox>().Single(box => box.IsReadOnly);
            while (transcript.Text?.Contains("Installed colo help checked.", StringComparison.Ordinal) != true)
                await Task.Delay(10, stop.Token);
            if (sends != 2) throw new Exception("An ordinary help question submitted a game command.");
            Console.WriteLine("PASS: Full automation submitted a model-planned command, and installed help lookup stayed read-only.");
        }
        catch (Exception ex) { failure = ex; }
        finally { fixture.Close(); stop.Cancel(); }
    });
    Dispatcher.UIThread.MainLoop(stop.Token);
    if (failure != null) throw failure;

    static async Task SendModelReply(HttpListenerContext request, object payload)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(payload);
        request.Response.ContentType = "application/json";
        request.Response.ContentLength64 = body.Length;
        await request.Response.OutputStream.WriteAsync(body);
        request.Response.Close();
    }

    static void Submit(GameAgentWindow panel, string text)
    {
        panel.GetLogicalDescendants().OfType<TextBox>().Single(b => !b.IsReadOnly).Text = text;
        panel.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Send"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}

static async Task CheckSharedAssistantSettings(Window owner)
{
    string directory = Directory.CreateTempSubdirectory("mtc-shared-assistant-").FullName;
    try
    {
        var first = new AppPreferences { ProgramDirectory = directory, GameAgentProvider = "openai" };
        first.GameAgentProviderModels["openrouter"] = "vendor/fixture";
        var second = new AppPreferences { ProgramDirectory = directory };
        var dialog = new GameAgentConfigWindow(first, new TextBlock { Text = "Current game details" });
        var shown = dialog.ShowDialog<bool>(owner);
        var combos = dialog.GetLogicalDescendants().OfType<ComboBox>().ToArray();
        var provider = combos.Single(box => box.SelectedItem is GameAgentProviderChoice);
        var compute = combos.Single(box => Equals(Avalonia.Automation.AutomationProperties.GetName(box), "Bundled inference"));
        var automation = combos.Single(box => Equals(Avalonia.Automation.AutomationProperties.GetName(box), "Automation mode"));
        if (automation.SelectedIndex != 0) throw new Exception("Ask must be the default automation mode.");
        if (compute.SelectedItem?.ToString() != "Auto (default)")
            throw new Exception("A fresh Assistant configuration did not show Auto as the default.");
        var key = dialog.GetLogicalDescendants().OfType<TextBox>().Single(box => box.PasswordChar == '*');
        key.Text = "openai-test-value";
        provider.SelectedItem = GameAgentProviders.Find("anthropic");
        key.Text = "anthropic-test-value";
        provider.SelectedItem = GameAgentProviders.Find("openrouter");
        key.Text = "openrouter-test-value";
        provider.SelectedItem = GameAgentProviders.Find("openai");
        if (key.Text != "openai-test-value")
            throw new Exception("Switching providers in one dialog discarded an unsaved key.");
        provider.SelectedItem = GameAgentProviders.Find("local");
        compute.SelectedIndex = 1;
        automation.SelectedIndex = 1;
        dialog.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, "Save"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!await shown)
            throw new Exception("Assistant configuration did not save.");
        second.ReloadGameAgentPreferences();
        if (second.GameAgentProvider != "local" || second.GameAgentCompute != AppPreferences.GameAgentComputeCpu ||
            !second.GameAgentFullAutomation ||
            second.GameAgentOpenAiApiKey != "openai-test-value" || second.GameAgentAnthropicApiKey != "anthropic-test-value" ||
            second.GameAgentOpenRouterApiKey != "openrouter-test-value" || second.ResolveGameAgentModel("openrouter") != "vendor/fixture")
            throw new Exception("A second MTC instance did not see the shared setting or a switched-away key was lost.");
        var canceled = new GameAgentConfigWindow(second);
        var canceledResult = canceled.ShowDialog<bool>(owner);
        canceled.GetLogicalDescendants().OfType<ComboBox>().Single(box => box.SelectedItem is GameAgentProviderChoice)
            .SelectedItem = GameAgentProviders.Find("openrouter");
        if (canceled.GetLogicalDescendants().OfType<TextBox>().Single(box => box.PasswordChar == '*').Text != "openrouter-test-value")
            throw new Exception("Selecting OpenRouter did not restore its saved key.");
        canceled.GetLogicalDescendants().OfType<TextBox>().Single(box => box.PasswordChar == '*').Text = "";
        canceled.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, "Cancel"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (await canceledResult)
            throw new Exception("Cancel saved changes to shared Assistant settings.");
        first.ReloadGameAgentPreferences();
        if (first.GameAgentOpenRouterApiKey != "openrouter-test-value")
            throw new Exception("Cancel removed a saved API key.");
        Console.WriteLine("PASS: shared configuration shows Auto, retains the OpenRouter, OpenAI, and Anthropic keys, and is visible to a second settings instance.");
    }
    finally { Directory.Delete(directory, recursive: true); }
}

static async Task CheckGameSelection()
{
    string directory = Directory.CreateTempSubdirectory("mtc-assistant-selection-").FullName;
    var prefs = new AssistantTestPreferences
    {
        ProgramDirectory = directory, ScriptsDirectory = Path.Combine(directory, "scripts"),
        UpdateChecksEnabled = false, GameAgentProvider = "local",
    };
    typeof(AppPreferences).GetProperty(nameof(AppPreferences.HasConfiguredSharedPaths))!.SetValue(prefs, true);
    Directory.CreateDirectory(prefs.ScriptsDirectory);
    AppPaths.SetConfiguredProgramDir(directory);
    var mainWindow = new MainWindow(prefs);
    try
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        void Call(string name, params object[] args) =>
            typeof(MainWindow).GetMethod(name, privateInstance)!.Invoke(mainWindow, args);
        var hostField = typeof(MainWindow).GetField("_deckAssistantHost", privateInstance)!;
        GameAgentWindow? Panel() => ((ContentControl?)hostField.GetValue(mainWindow))?.Content as GameAgentWindow;
        GameAgentContextSnapshot Context(GameAgentWindow panel) =>
            ((Func<GameAgentContextSnapshot>)typeof(GameAgentWindow).GetField("_getContext", privateInstance)!.GetValue(panel)!)();
        bool Shows(GameAgentWindow panel, string name) =>
            panel.GetLogicalDescendants().OfType<TextBlock>().Any(label => label.Text == name);

        mainWindow.Show();
        Call("SetSkin", true);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (hostField.GetValue(mainWindow) == null || Panel() != null)
            throw new Exception("An unconfigured console should wait for game selection.");

        // This is still the original console. Initialize only the bound name first,
        // just as profile selection does before the tab's embedded fields are captured.
        typeof(MainWindow).GetField("_embeddedGameName", privateInstance)!.SetValue(mainWindow, "assistant_test");
        Call("UpdateWindowTitle");
        var selected = Panel() ?? throw new Exception("Selecting a game did not attach the Assistant.");
        if (!Shows(selected, "assistant_test") || Context(selected).GameName != "assistant_test")
            throw new Exception("The dock title and request scope must follow the selected game.");
        var dock = (ContentControl)hostField.GetValue(mainWindow)!;
        var rail = (Grid)dock.GetVisualParent()!;
        var reports = (ContentControl)typeof(MainWindow).GetField("_commandDeckReportsHost", privateInstance)!.GetValue(mainWindow)!;
        var composer = selected.GetLogicalDescendants().OfType<TextBox>().Single(box => !box.IsReadOnly);
        var model = selected.GetLogicalDescendants().OfType<Button>()
            .Single(button => Equals(ToolTip.GetTip(button), "Model and live context"));
        void LayoutAt(double height)
        {
            mainWindow.Height = height;
            mainWindow.UpdateLayout();
        }
        void CheckComposer()
        {
            Point origin = composer.TranslatePoint(default, dock)!.Value;
            if (composer.Bounds.Height < 40 || origin.Y + composer.Bounds.Height > dock.Bounds.Height + 1)
                throw new Exception("The compact Assistant clipped its input box.");
        }

        LayoutAt(1050);
        double dockFraction = dock.Bounds.Height / rail.Bounds.Height;
        if (dockFraction is <= 0 or >= 1 || reports.Bounds.Height <= 0)
            throw new Exception("The Assistant and reports must share the Command Deck rail.");
        CheckComposer();
        LayoutAt(610);
        CheckComposer();
        var transcript = selected.GetLogicalDescendants().OfType<TextBox>().Single(box => box.IsReadOnly);
        double transcriptHeight = transcript.Bounds.Height;
        model.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        mainWindow.UpdateLayout();
        CheckComposer();
        var settingsDialog = mainWindow.OwnedWindows.Single(window => window.Title == "MTC Assistant Settings");
        if (transcript.Bounds.Height != transcriptHeight ||
            !settingsDialog.GetLogicalDescendants().OfType<ScrollViewer>().Any())
            throw new Exception("Opening Assistant settings changed transcript height or omitted the settings scroller.");
        settingsDialog.Close();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        model.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        mainWindow.OwnedWindows.Single(window => window.Title == "MTC Assistant Settings").Close();
        Console.WriteLine("PASS: Assistant settings reopen without squeezing the Command Deck transcript or composer");

        Call("OnGameConnected");
        if (!ReferenceEquals(Panel(), selected))
            throw new Exception("Connecting to the same game replaced the conversation.");

        typeof(MainWindow).GetField("_embeddedGameName", privateInstance)!.SetValue(mainWindow, null);
        Call("ApplyProfile", new ConnectionProfile { Name = "game" });
        var replacement = Panel() ?? throw new Exception("A profile actually named game was treated as empty.");
        if (ReferenceEquals(selected, replacement) || !Shows(replacement, "game") || Context(replacement).GameName != "game")
            throw new Exception("Switching the same console to another profile did not rebind the Assistant.");
        Console.WriteLine("PASS: Command Deck Assistant binds an initially empty console at game selection and keeps its conversation on connect");
    }
    finally
    {
        mainWindow.Close();
        Directory.Delete(directory, recursive: true);
    }
}

static async Task CheckRpcRouting()
{
    string directory = Directory.CreateTempSubdirectory("mtc-rpc-routing-").FullName;
    var prefs = new AssistantTestPreferences
    {
        ProgramDirectory = directory, ScriptsDirectory = Path.Combine(directory, "scripts"),
        UpdateChecksEnabled = false,
    };
    typeof(AppPreferences).GetProperty(nameof(AppPreferences.HasConfiguredSharedPaths))!.SetValue(prefs, true);
    Directory.CreateDirectory(prefs.ScriptsDirectory);
    AppPaths.SetConfiguredProgramDir(directory);
    var window = new MainWindow(prefs);
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var tabs = new List<TelnetClient>();
    var peers = new List<TcpClient>();
    try
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var windowType = typeof(MainWindow);
        window.Show();
        windowType.GetMethod("CreateStagedMtcTab", flags)!.Invoke(window, null);
        var liveTabs = (IList)windowType.GetField("_mtcTabs", flags)!.GetValue(window)!;
        if (liveTabs.Count != 2) throw new Exception("Expected two tabs.");
        var owner = liveTabs[0]!;
        var selected = liveTabs[1]!;
        var tabType = owner.GetType();
        var ownerInput = new List<string>();
        var selectedInput = new List<string>();
        Action<byte[]> sink = data => selectedInput.Add(Encoding.Latin1.GetString(data));
        windowType.GetMethod("SetTerminalInputHandler", flags)!.Invoke(window, [sink]);
        tabType.GetProperty("TerminalInputHandler")!.SetValue(owner,
            (Action<byte[]>)(data => ownerInput.Add(Encoding.Latin1.GetString(data))));
        tabType.GetProperty("EmbeddedGameName")!.SetValue(owner, "rpc-owner");
        tabType.GetProperty("JsonRpcEnabled")!.SetValue(owner, true);
        foreach (object tab in liveTabs)
        {
            var telnet = (TelnetClient)tabType.GetProperty("Telnet")!.GetValue(tab)!;
            tabs.Add(telnet);
            var accept = listener.AcceptTcpClientAsync();
            await telnet.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
            peers.Add(await accept);
        }

        var agent = (GameAgentRuntime)tabType.GetProperty("GameAgent")!.GetValue(owner)!;
        var bridge = (MtcRpcBridge)windowType.GetMethod("BuildMtcRpcBridge", flags)!.Invoke(window, [owner])!;
        using (var server = new MtcJsonRpcServer(bridge))
        using (var socket = new ClientWebSocket())
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            var portProbe = new TcpListener(IPAddress.Loopback, 0);
            portProbe.Start();
            int port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
            portProbe.Stop();
            server.ApplyOptions(new MtcJsonRpcServerOptions
            {
                Enabled = true, BindAddress = "127.0.0.1", Port = port, AuthToken = "headless-test",
            });
            tabType.GetProperty("JsonRpcServer")!.SetValue(owner, server);
            socket.Options.SetRequestHeader("Authorization", "Bearer headless-test");
            await socket.ConnectAsync(new UriBuilder(server.Endpoint) { Scheme = "ws" }.Uri, timeout.Token);

            async Task SendRpc(string request) => await socket.SendAsync(Encoding.UTF8.GetBytes(request).AsMemory(),
                WebSocketMessageType.Text, true, timeout.Token);

            async Task<JsonElement> ReadRpc()
            {
                byte[] buffer = new byte[4096];
                using var payload = new MemoryStream();
                ValueWebSocketReceiveResult read;
                do
                {
                    read = await socket.ReceiveAsync(buffer.AsMemory(), timeout.Token);
                    if (read.MessageType != WebSocketMessageType.Text) throw new Exception("Expected an RPC reply.");
                    payload.Write(buffer, 0, read.Count);
                }
                while (!read.EndOfMessage);
                using var document = JsonDocument.Parse(payload.ToArray());
                return document.RootElement.Clone();
            }

            await SendRpc("""{"jsonrpc":"2.0","id":1,"method":"mtc.subscribe"}""");
            if (!(await ReadRpc()).GetProperty("result").GetProperty("subscribed").GetBoolean())
                throw new Exception("Headless RPC subscription failed.");
            await peers[1].GetStream().WriteAsync("Other tab output.\r\n"u8.ToArray());
            await peers[0].GetStream().WriteAsync(
                "There are currently 29 colonists ready to leave Terra.\r\nCommand [TL=00:00:00]:[1] (?=Help)? :\r\n"u8.ToArray());
            bool sawStock = false;
            bool sawPrompt = false;
            while (!sawStock || !sawPrompt)
            {
                var evt = (await ReadRpc()).GetProperty("params");
                string? line = evt.GetProperty("plainText").GetString();
                if (evt.GetProperty("gameName").GetString() != "rpc-owner" || line == "Other tab output.")
                    throw new Exception("Headless RPC streamed another tab's text.");
                sawStock |= evt.GetProperty("kind").GetInt32() == (int)GameAgentEventKind.ServerLine &&
                    line == "There are currently 29 colonists ready to leave Terra.";
                sawPrompt |= evt.GetProperty("kind").GetInt32() == (int)GameAgentEventKind.ServerPrompt &&
                    line?.StartsWith("Command [TL=", StringComparison.Ordinal) == true;
            }

            var streamed = await bridge.GetRecentEventsAsync(50, false);
            if (agent.IsActive || agent.EventLogPath.Length != 0 ||
                Directory.EnumerateFiles(directory, "events-*.jsonl", SearchOption.AllDirectories).Any() ||
                !streamed.Any(evt => evt.PlainText == "There are currently 29 colonists ready to leave Terra."))
            {
                throw new Exception("Headless RPC must retain recent events without starting the disk recorder.");
            }

            var handler = tabType.GetProperty("TerminalInputHandler")!;
            var savedHandler = handler.GetValue(owner);
            var observeInput = windowType.GetMethod("ObserveGameAgentClientInput", flags)!;
            handler.SetValue(owner, (Action<byte[]>)(bytes => observeInput.Invoke(window, [bytes])));
            var submitted = await bridge.SendCommandAsync("private-test-input", false);
            handler.SetValue(owner, savedHandler);
            if (!submitted.Success) throw new Exception("Failed to simulate terminal input.");
            var input = (await ReadRpc()).GetProperty("params");
            if (input.GetProperty("kind").GetInt32() != (int)GameAgentEventKind.ClientInput ||
                input.GetProperty("plainText").GetString() != "[terminal input]" ||
                input.GetProperty("metadata").GetProperty("inputHex").GetString() != "")
            {
                throw new Exception("Headless RPC must observe input boundaries without logging keystrokes.");
            }

            await SendRpc("""{"jsonrpc":"2.0","id":2,"method":"mtc.unsubscribe"}""");
            if ((await ReadRpc()).GetProperty("result").GetProperty("subscribed").GetBoolean() || server.HasSubscribedClients)
                throw new Exception("Headless RPC subscription did not release the observer.");
            var idleObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tabs[0].TextLineAnsiReceived += (_, line) =>
            {
                if (line.Trim() == "Unsubscribed output.") idleObserved.TrySetResult();
            };
            await peers[0].GetStream().WriteAsync("Unsubscribed output.\r\n"u8.ToArray());
            await idleObserved.Task.WaitAsync(timeout.Token);
            if ((await bridge.GetRecentEventsAsync(50, false)).Any(evt => evt.PlainText == "Unsubscribed output."))
                throw new Exception("Headless RPC left terminal observation active after unsubscribing.");
            tabType.GetProperty("JsonRpcServer")!.SetValue(owner, null);
            Console.WriteLine("PASS: authenticated RPC streams only the owning background tab with the Assistant closed and disk recording off");
        }

        agent.Activate("rpc-owner");
        var prompt = new GameAgentEvent
        {
            GameName = "rpc-owner", Kind = GameAgentEventKind.ServerPrompt, PlainText = "Citadel command (?=help)",
        };
        agent.Record(prompt);
        var context = await Task.Run(() => bridge.GetContextAsync(0));
        if (context.GameName != "rpc-owner") throw new Exception("RPC did not read from its owning tab.");
        var plain = await Task.Run(() => bridge.SendCommandAsync("first", true));
        var guarded = await Task.Run(() => bridge.SendPromptCommandAsync!(new MtcRpcPromptCommand
        {
            GameName = context.GameName, Prompt = prompt.PlainText, PromptTimestamp = prompt.Timestamp,
            Command = "second\r", AppendEnter = true,
        }));
        if (!plain.Success || !guarded.Success || !ownerInput.SequenceEqual(["first\r", "second\r"]) || selectedInput.Count != 0)
            throw new Exception("RPC wrote to the selected tab or changed the command bytes.");

        tabType.GetProperty("TerminalInputHandler")!.SetValue(owner, null);
        if ((await bridge.SendCommandAsync("must not fall back", true)).Success || selectedInput.Count != 0)
            throw new Exception("An unwired owner fell back to the selected tab.");
        if ((int)windowType.GetField("_activeMtcTabId", flags)!.GetValue(window)! != (int)tabType.GetProperty("Id")!.GetValue(selected)!)
            throw new Exception("A background RPC changed the selected tab.");
        Console.WriteLine("PASS: normal and guarded RPC input reach only the owning tab while a different tab is selected");
    }
    finally
    {
        foreach (var telnet in tabs) telnet.Disconnect();
        foreach (var peer in peers) peer.Dispose();
        window.Close();
        Directory.Delete(directory, recursive: true);
    }
}

sealed class AssistantTestPreferences : AppPreferences
{
    public override void Save() { }
}

sealed class AssistantTestApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());
}
