using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using MTC;

internal static class AssistantEverydayTests
{
    // Expected values are specified by the v20 BinaryWriter fixture, independently of the assistant.
    private static readonly (string Question, string Answer)[] DatabaseCases =
    [
        ("How many sectors do I have in this game with planets in them?", "You have 1 sector with planets in it."),
        ("How many sectors contain planets?", "You have 1 sector with planets in it."),
        ("how many of my sectors have my planets in them?", "The saved database shows no figged sectors with at least 1 of your personal or corporate planets."),
        ("how many sectors have my planets in them?", "The saved database shows no sectors with at least 1 of your personal or corporate planets."),
        ("Tell me the number of sectors in my grid with my planets.", "The saved database shows no figged sectors with at least 1 of your personal or corporate planets."),
        ("How many of my figged sectors contain planets I own?", "The saved database shows no figged sectors with at least 1 of your personal or corporate planets."),
        ("How many sectors in my grid have five or more of my planets?", "The saved database shows no figged sectors with at least 5 of your personal or corporate planets."),
        ("Which sectors contain no fewer than two planets?", "The saved database shows 1 sector with at least 2 planets.\nSector 42 has 2 matching planets."),
        ("How many sectors have at least 2 planets?", "The saved database shows 1 sector with at least 2 planets."),
        ("Which sectors have 2 or more planets?", "The saved database shows 1 sector with at least 2 planets.\nSector 42 has 2 matching planets."),
        ("Show me sectors with at least 3 planets.", "The saved database shows no sectors with at least 3 planets."),
        ("In v20, how many of my sectors have 5 or more of my planets in them?", "The saved database shows no figged sectors with at least 5 of your personal or corporate planets."),
        ("In v20, how many of my sectors have 2 or more planets?", "The saved database shows 1 figged sector with at least 2 planets."),
        ("How many known ports are there?", "The saved database has 1 recorded port."),
        ("how many ports are in this game that I know about?", "The saved database has 1 recorded port."),
        ("How many ports in this game do I know about?", "The saved database has 1 recorded port."),
        ("how many ports do I have data for?", "The saved database has 1 recorded port."),
        ("How many ports do we have records on in this game?", "The saved database has 1 recorded port."),
        ("Count the number of ports in the saved database.", "The saved database has 1 recorded port."),
        ("how many upgraded ports do I have in this game?", "The saved database shows no active trading ports with an estimated capacity of at least 10,000 units in one or more commodities."),
        ("How many ports are known?", "The saved database has 1 recorded port."),
        ("How many planets are there?", "The saved database has 2 recorded planets."),
        ("How many sectors are explored?", "The saved database shows 2 explored sectors."),
        ("How many figged sectors are there?", "You have 2 recorded figged sectors."),
        ("How many known sectors are there?", "The saved database has 2 recorded sectors."),
        ("How many sectors are in the universe?", "There are 100,000 sectors in this universe."),
        ("How many ships are there?", "The saved database has 2 recorded ships."),
        ("How many traders are recorded?", "The saved database has 2 recorded traders."),
        ("How many deadends are known?", "The saved database has 0 recorded deadends."),
        ("Where is StarDock?", "StarDock is in sector 6543."),
        ("What sector is Rylos in?", "Rylos is in sector 12."),
        ("Where is Alpha Centauri?", "Alpha Centauri is in sector 11."),
        ("Which sectors warp from sector 42?", "Outgoing warps from sector 42: 70000."),
        ("Which sectors warp to sector 70000?", "Incoming warps to sector 70000: 42."),
        ("What's the shortest route from sector 42 to sector 70000?", "Sector 70000 is 1 hop from sector 42 on the recorded route. 42 → 70000."),
        ("How many hops from 70000 to 42?", "Sector 42 is 1 hop from sector 70000 on the recorded route. 70000 → 42."),
        ("Show me the route from sector 42 to StarDock.", "The saved database has no recorded route from sector 42 to sector 6543."),
        ("What is the density of sector 42?", "The recorded density in sector 42 is 987."),
        ("What's the navigation hazard in sector 42?", "The recorded navigation hazard in sector 42 is 7%."),
        ("How many fighters are in sector 42?", "Sector 42 has 1,234 fighters."),
        ("how many sectors do I currently have fighters in", "The saved database shows your personal or corporate fighters in 0 sectors."),
        ("how many sectors of mine had fighters in them", "The saved database shows your personal or corporate fighters in 0 sectors."),
        ("How many sectors have my deployed fighters?", "The saved database shows your personal or corporate fighters in 0 sectors."),
        ("Tell me the number of sectors with our fighters.", "The saved database shows your corporation’s fighters in 0 sectors."),
        ("Which sectors have fighters in them?", "The saved database shows fighters in 2 sectors.\nSector 42.\nSector 70000."),
        ("How many armids in sector 42?", "Sector 42 has 17 armid mines."),
        ("How many limpets are in sector 42?", "Sector 42 has 23 limpet mines."),
        ("Is there a port in sector 42?", "Sector 42 has a BSB port named Port café."),
        ("Is there a port in sector 70000?", "The saved database shows no port in sector 70000."),
        ("Does the port in sector 42 buy equipment?", "Yes. The port in sector 42 buys equipment."),
        ("Does port 42 sell equipment?", "No. The port in sector 42 buys equipment."),
        ("Does the port in sector 42 sell organics?", "Yes. The port in sector 42 sells organics."),
        ("Does the port in sector 42 buy fuel ore?", "Yes. The port in sector 42 buys fuel ore."),
        ("How much equipment is in port 42?", "The port in sector 42 has a recorded quantity of 12,002 units of equipment."),
        ("Where is planet #22?", "Planet #22 is in sector 42."),
        ("What sector is planet 23 in?", "Planet #23 is in sector 42."),
        ("Where is planet 999?", "Planet #999 is missing from the saved database."),
        ("How many planets are in sector 42?", "Sector 42 has 2 recorded planets."),
        ("How many planets are in sector 70000?", "Sector 70000 has 0 recorded planets."),
        ("How much equipment is on planet #22?", "Planet #22 has 2,000,000 units of equipment."),
        ("What is the equipment count for planet with ID 22?", "Planet #22 has 2,000,000 units of equipment."),
        ("How much fuel ore is on planet 22?", "Planet #22 has 3,000,000 units of fuel ore."),
        ("How much organics is on planet 22?", "Planet #22 has 4,000,000 units of organics."),
        ("What is the citadel level of planet 22?", "Planet #22 has a level 6 citadel."),
        ("What is the shield status of planet 22?", "Planet #22 is shielded."),
        ("What is the treasury balance on planet 22?", "Planet #22 has 1,414,593,112,947 credits in its citadel treasury."),
        ("How many fighters are on planet 22?", "Planet #22 has 7,654 fighters."),
        ("What is the equipment on planet 23?", "The saved database has no recorded value for equipment on planet #23."),
        ("How many equipment colonists are on planet #22?", "Planet #22 has 333 equipment colonists."),
        ("Which planet has the most equipment on board?", "Planet #22 (Planet café) has 2,000,000 units of equipment."),
        ("List planets in sector 42.", "The saved database shows 2 matching planets.\nPlanet #22 (Planet café) is in sector 42.\nPlanet #23 (Unknown planet) is in sector 42."),
        ("List traders in sector 42.", "Trader café is recorded in sector 42 in a Scout."),
        ("List ships in sector 42.", "Ship café, a Merchant Cruiser owned by Owner café, is recorded in sector 42."),
        ("Show me sectors with planets with more than 1 million equipment on board.", "Sector 42."),
        ("List planets with at least 2 million equipment.", "Planet #22 has 2,000,000 units of equipment."),
        ("List planets with less than 1 million equipment.", "The saved database has no matching planets."),
        ("In the current game, where is planet 22?", "Planet #22 is in sector 42."),
        ("In other_game, how many known ports are there?", "This query names other_game, but the selected game is v20. Open other_game to query it."),
    ];

    internal static void Run(string launcher, string xdbDirectory)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        Exception? failure = null;
        bool finished = false;
        Dispatcher.UIThread.Post(async () =>
        {
            try { await RunAsync(launcher, xdbDirectory, stop.Token); }
            catch (Exception ex) { failure = ex; }
            finally { finished = true; stop.Cancel(); }
        });
        Dispatcher.UIThread.MainLoop(stop.Token);
        if (failure != null) throw failure;
        if (!finished) throw new Exception("Everyday Assistant evaluation did not finish.");
    }

    private static async Task RunAsync(string launcher, string xdbDirectory, CancellationToken token)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        string root = Directory.CreateTempSubdirectory("mtc-everyday-").FullName;
        var start = new ProcessStartInfo(Path.GetFullPath(launcher))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
        };
        start.Environment["TWX_GAMES_DIR"] = Path.GetFullPath(xdbDirectory);
        start.Environment["TWX_LIST_DIR"] = root;
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        // Any request that falls through to an inference endpoint must fail this suite.
        start.Environment["TWXDB_PLANNER_URL"] = "http://127.0.0.1:1";
        using var service = Process.Start(start) ?? throw new Exception("Could not launch the packaged TWXDB Assistant.");
        try
        {
            File.WriteAllText(Path.Combine(root, "2026-11-20 v20.log"), "Port café was recorded in sector 42.\n");
            var context = new GameAgentContextSnapshot
            {
                GameName = "v20", Connected = true, CurrentSector = 42, CurrentPrompt = "Command",
                TraderName = "Test Pilot", Corp = 2, Credits = 42_000, Host = "fixture.invalid", Port = 2002,
                Fighters = 2_000, Shields = 400, HoldsEmpty = 10, HoldsTotal = 20,
            };
            int databaseRequests = 0;
            string? lastQuestion = null;
            async Task<string?> Query(GameAgentContextSnapshot selected, string question, bool recognizedOnly,
                CancellationToken cancellation)
            {
                int id = ++databaseRequests;
                lastQuestion = question;
                await service.StandardInput.WriteLineAsync(TwxdbAssistantService.BuildQueryRequest(
                    id, selected.GameName, question, selected.TraderName, selected.Corp, recognizedOnly).AsMemory(), cancellation);
                await service.StandardInput.FlushAsync(cancellation);
                string line = await service.StandardOutput.ReadLineAsync(cancellation)
                    ?? throw new Exception("The packaged TWXDB service stopped before answering.");
                using var document = JsonDocument.Parse(line);
                return recognizedOnly
                    ? TwxdbAssistantService.ReadTryQueryReply(document.RootElement, id, selected.GameName)
                    : TwxdbAssistantService.ReadQueryReply(document.RootElement, id, selected.GameName);
            }

            var frame = new Border { Height = 400, VerticalAlignment = VerticalAlignment.Bottom };
            var panel = new GameAgentWindow(() => context,
                (_, _) => throw new Exception("The questions must not send console input."),
                _ => throw new Exception("The questions must not run commands."),
                new AppPreferences { GameAgentProvider = "local" }, context.GameName, () => { },
                command => command == "colo" ? new("colo", "colo.cts", "Colonize the current planet.") : null,
                () => [new("colo", "colo.cts", "Colonize the current planet.")], () => root,
                async (selected, question, cancellation) => (await Query(selected, question, false, cancellation))!,
                _ => throw new Exception("The questions must not execute scripts."), () => null,
                (selected, question, cancellation) => Query(selected, question, true, cancellation),
                (_, height) => frame.Height = height ?? frame.Height);
            frame.Child = panel;
            var window = new Window { Content = frame, Width = 420, Height = 500 };
            window.Show();
            try
            {
                var grip = panel.GetLogicalDescendants().OfType<Border>().Single(border =>
                    Avalonia.Automation.AutomationProperties.GetName(border) == "Resize MTC Assistant vertically");
                Point startPoint = grip.TranslatePoint(new Point(100, grip.Bounds.Height / 2), window)
                    ?? throw new Exception("Assistant resize grip was not laid out.");
                Point endPoint = new(startPoint.X + 50, startPoint.Y - 60);
                window.MouseDown(startPoint, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(endPoint, RawInputModifiers.LeftMouseButton);
                window.MouseUp(endPoint, MouseButton.Left, RawInputModifiers.None);
                if (frame.Height != 460)
                    throw new Exception($"The Assistant top grip did not use vertical drag distance. Height: {frame.Height}.");

                var boxes = panel.GetLogicalDescendants().OfType<TextBox>().ToArray();
                var input = boxes.Single(box => !box.IsReadOnly);
                var transcript = boxes.Single(box => box.IsReadOnly && double.IsPositiveInfinity(box.MaxHeight));
                var send = panel.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, "Send"));
                var localCases = new (string Question, string Answer)[]
                {
                    ("Where am I?", "You are in sector 42."),
                    ("What prompt am I at?", "You are at the Command prompt."),
                    ("How many credits do I have?", "You have 42,000 credits."),
                    ("How many fighters do I have?", "Your ship has 2,000 fighters."),
                    ("How many shields are on my ship?", "Your ship has 400 shields."),
                    ("How many empty holds do I have?", "You have 10 empty cargo holds out of 20."),
                    ("Show the game log", "Port café was recorded in sector 42."),
                    ("What does colo do?", "Colonize the current planet."),
                    ("Show available commands", "colo"),
                };
                int passed = 0;
                foreach (var (question, answer) in DatabaseCases.Concat(localCases))
                {
                    int before = transcript.Text?.Length ?? 0;
                    int queriesBefore = databaseRequests;
                    input.Text = question;
                    send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    string reply = "";
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
                    wait.CancelAfter(TimeSpan.FromSeconds(4));
                    try
                    {
                        string submitted = $"You:\n{question}\n\n";
                        while (reply.Length <= submitted.Length)
                        {
                            await Task.Delay(10, wait.Token);
                            reply = (transcript.Text ?? "")[before..].ReplaceLineEndings("\n");
                        }
                        reply = reply[submitted.Length..].Trim();
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                    bool db = DatabaseCases.Any(item => item.Question == question);
                    bool correctRoute = db
                        ? databaseRequests == queriesBefore + 1 && lastQuestion == question
                        : databaseRequests == queriesBefore;
                    bool correctReply = db
                        ? reply == "Assistant:\n" + answer
                        : reply.Contains(answer, StringComparison.Ordinal);
                    bool clean = !reply.Contains("TWXDB:", StringComparison.Ordinal) &&
                                 !reply.Contains("structuredContent", StringComparison.Ordinal) &&
                                 !reply.Contains("local observer", StringComparison.OrdinalIgnoreCase);
                    if (correctRoute && correctReply && clean) passed++;
                    else Console.WriteLine($"FAIL | {question}\n  Expected: {answer}\n  Received: {reply}\n  Route correct: {correctRoute}");
                }
                int total = DatabaseCases.Length + localCases.Length;
                Console.WriteLine($"Everyday MTC Assistant: {passed}/{total} passed ({DatabaseCases.Length} database and {localCases.Length} local lookups).");
                if (passed != total) throw new Exception("Everyday Assistant regressions failed.");
            }
            finally { window.Close(); }
        }
        finally
        {
            if (!service.HasExited) service.Kill();
            await service.WaitForExitAsync();
            Directory.Delete(root, recursive: true);
        }
    }
}
