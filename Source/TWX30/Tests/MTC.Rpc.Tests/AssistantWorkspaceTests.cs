using System.Text.Json;
using MTC;

internal static class AssistantWorkspaceTests
{
    public static async Task RunAsync(bool useInstalledAssistant)
    {
        string root = Directory.CreateTempSubdirectory("mtc-assistant-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "modes", "resource"));
            Directory.CreateDirectory(Path.Combine(root, "local", "modes", "resource"));
            Directory.CreateDirectory(Path.Combine(root, "Help"));
            File.WriteAllText(Path.Combine(root, "modes", "resource", "colo.cts"), "");
            File.WriteAllText(Path.Combine(root, "Help", "colo.txt"), "Gets colonists from Terra. colo s [cycles]");
            File.WriteAllText(Path.Combine(root, "modes", "resource", "farm.cts"), "");
            File.WriteAllText(Path.Combine(root, "local", "modes", "resource", "farm.cts"), "");
            File.WriteAllText(Path.Combine(root, "local", "modes", "resource", "farm.ts"),
                "setvar $help~help[1] $help~tab&\"Collect organics and equipment from other planets.\"\nhalt\n");
            var service = new MTC.mombot.mombotService();
            service.ApplyConfig(new() { ScriptRoot = root });
            var catalog = service.ReadAssistantCatalog();
            Check(catalog.Count(x => x.Command == "farm") == 1 && catalog.Single(x => x.Command == "farm").Help.Contains("Collect organics"), "Local override was missed");
            File.WriteAllText(Path.Combine(root, "local", "_farm.cts"), "");
            File.WriteAllText(Path.Combine(root, "local", "_farm.ts"), "setvar $help~help[1] $help~tab&\"Legacy local help\"\n");
            var legacy = service.ReadAssistantCatalog().Single(x => x.Command == "farm");
            Check(legacy.Source == service.ResolveAssistantScript("farm")?.Module.FullPath &&
                  legacy.Source.EndsWith("_farm.cts", StringComparison.Ordinal) && legacy.Help.Contains("Legacy local help"),
                "The planner and dispatcher did not agree on legacy override precedence.");
            Check(!service.ExecuteApprovedAssistantScript("farm", "", Path.Combine(root, "wrong.cts")).Success,
                "An approval could dispatch a different module.");
            Check(!service.ExecuteApprovedAssistantScript("farm", "1 2 3 4 5 6 7 8 9", legacy.Source).Success,
                "An overlong approval would silently truncate the arguments.");
            Check(GameAgentWorkspace.FindScripts(catalog, "colonize this planet for five cycles").First().Command == "colo", "Colonization did not retrieve colo help");
            Check(GameAgentWorkspace.FindScripts(catalog, "collect organics and equipment").First().Command == "farm", "Retrieval is not using installed help");
            Check(GameAgentWorkspace.Route("How many ports are known?").Kind == GameAgentRequestKind.Database, "DB request went to the general model");
            Check(GameAgentWorkspace.Route("/log makeports").Text == "makeports", "Literal log search lost its query");
            Check(GameAgentWorkspace.Route("What does colo do?") == new GameAgentRequest(GameAgentRequestKind.Script, "colo"), "Script lookup was not recognized");
            Check(!GameAgentWorkspace.TrySplitCommand("colo s|other", out _, out _) &&
                  !GameAgentWorkspace.TrySplitCommand("colo s\r\nother", out _, out _), "Command chaining was accepted");
            Check(!GameAgentWorkspace.RefersToLandedPlanet("colonize these five planets") &&
                  GameAgentWorkspace.RefersToLandedPlanet("colonize this planet for 5 cycles"), "Planet-list request could be reduced to one planet");
            var context = Context();
            var approval = new GameAgentScriptApproval("colo s 5", "colo.cts", context, new object());
            Check(GameAgentWorkspace.ValidateExecution(approval, context) == null, "Valid landed proposal was rejected");
            Check(GameAgentWorkspace.ValidateExecution(approval, Context(game: "other")) != null &&
                  GameAgentWorkspace.ValidateExecution(approval, Context(prompt: "Planet")) != null &&
                  GameAgentWorkspace.ValidateExecution(approval, Context(sector: 22)) != null &&
                  GameAgentWorkspace.ValidateExecution(approval, Context(events: [new() { Kind = GameAgentEventKind.ClientInput }])) != null &&
                  GameAgentWorkspace.ValidateExecution(approval, Context(scripts: [new() { Name = "farm.cts" }])) != null,
                "Changed state was allowed to execute a command");
            Check(GameAgentWorkspace.ValidateExecution(approval with { Command = "colo s 12 13 14" }, context) != null,
                "Planet IDs were accepted as colo arguments");
            var options = catalog.Where(item => item.Command == "colo").ToArray();
            Check(GameAgentPlanning.ReadDraft("send colo s", "colonize this planet", options) == null &&
                DraftColo("s 5", "colonize this planet with 5 speed cycles", [])?.CommandLine == "colo s 5" &&
                DraftColo("s 51", "colonize planet 51 in speed mode", [51])?.CommandLine == null &&
                DraftColo("s 51", "colonize planet 51 for 5 speed cycles", [51])?.CommandLine == null &&
                DraftColo("s 3 51 70", "colonize planets 51 and 70 for 3 speed cycles", [51, 70])?.CommandLine == "colo s 3" &&
                DraftColo("s 3 70 51", "colonize planets 51 and 70 for 3 speed cycles", [51, 70])?.CommandLine == null,
                "Unstructured text or a registry number was accepted as a command argument.");

            GameAgentPlan? DraftColo(string args, string request, int[] targets)
            {
                var payload = JsonSerializer.Serialize(new { command = "colo", args, targetKind = "planet", targets });
                var draft = GameAgentPlanning.ReadDraft(payload, request, options);
                return draft == null ? null : GameAgentPlanning.GroundDraft(draft, request);
            }
            const string missingColoTargets =
                """{"command":"colo","args":null,"targetKind":"planet","targets":null,"question":"Which planet IDs, mode and limit?"}""";
            var missing = GameAgentPlanning.ReadDraft(missingColoTargets, "Colonize these five planets.", options);
            Check(missing is { CommandLine: null, Question: not null } && missing.Targets.Length == 0 &&
                GameAgentPlanning.ReadDraft(
                    """{"command":"colo","args":"s 5","targetKind":"planet","targets":null,"question":null}""",
                    "Colonize these five planets.", options) == null, "Missing targets became executable.");
            var navigation = new GameAgentPlan("twarp", "642 p", "sector", [642], ["Command"], null);
            Check(GameAgentPlanning.ReviewableSector(navigation, "Transwarp to sector 642") == 642 &&
                  GameAgentPlanning.ReviewableSector(navigation with { Arguments = "641 p" }, "Transwarp to sector 642") == null &&
                  GameAgentWorkspace.ValidateExecution(approval with { Command = "twarp 642 p", SectorTarget = 642 }, context) != null,
                "A model-only or out-of-range destination passed target validation.");

            var normalizedTravel = GameAgentPlanning.GroundDraft(navigation with { TargetKind = "none", Targets = [] },
                "Transwarp to sector 642");
            var normalizedBuy = GameAgentPlanning.GroundDraft(new("buy", "equipment best 4 under200", "none", [], [], null),
                "Buy equipment for four cycles at best price. Use the under-200 holds override.");
            Check(normalizedTravel.Targets.SequenceEqual(new[] { 642 }) && normalizedBuy.CommandLine == "buy e b 4 override" &&
                  GameAgentPlanning.GroundDraft(normalizedTravel with { Targets = [] }, "I have 642 fighters").Targets.Length == 0,
                "Command normalization used an unsupported flag or made up a sector target.");

            var portDraft = new GameAgentPlan("makeports", "type:sbb file:rim.list p", "none", [], ["Citadel"], null);
            var exactPort = GameAgentPlanning.GroundDraft(portDraft, "Build SSB ports using rim.list. Use owned resident planets.");
            var pairs = GameAgentPlanning.GroundDraft(portDraft with { Arguments = "file:rim.list pairs type:sbs" },
                "Use rim.list to build complementary SBS and SSB port pairs.");
            var portQuestion = GameAgentPlanning.GroundDraft(portDraft with { Arguments = null, Question = "Provide the sector list." },
                "Build SSB ports in sectors 531 and 748.");
            Check(portQuestion.TargetKind == "sector" && portQuestion.Targets.SequenceEqual(new[] { 531, 748 }) &&
                  portQuestion.CommandLine == null && exactPort.CommandLine == "makeports file:rim.list p type:ssb" &&
                  pairs.CommandLine == "makeports file:rim.list pairs" &&
                  GameAgentPlanning.GroundDraft(portDraft, "Build SSB ports in sectors 531 and 748.").Question != null &&
                  GameAgentPlanning.GroundDraft(portDraft, "Build SSB ports using rim.list.backup.").Question != null,
                "Port draft accepted a model default or a list the user did not identify.");

            File.WriteAllText(Path.Combine(root, "2026-11-18 sample.log"), "older sample");
            File.WriteAllText(Path.Combine(root, "2026-11-19 other.log"), "wrong game");
            File.WriteAllText(Path.Combine(root, "2026-11-19 sample.log"),
                new string('a', 270_000) + "\nnewest sample café\n", System.Text.Encoding.Latin1);
            File.WriteAllText(Path.Combine(root, "sample_debug.log"), "debug sample\n");
            Check(GameAgentWorkspace.ReadLog(root, "sample", false, "sample").Contains("newest sample café") &&
                  !GameAgentWorkspace.ReadLog(root, "sample", false, "older").Contains("older sample") &&
                  !GameAgentWorkspace.ReadLog(root, "sample", false, "wrong").Contains("wrong game") &&
                  GameAgentWorkspace.ReadLog(root, "sample", true, "").Contains("debug sample"), "Log lookup crossed date or game scope");
            using var db = JsonDocument.Parse("""{"structuredContent":{"answer":{"game":"sample","xdb_mtime":"now","count":1,"result":[{"sector":25}]},"saved_file":{"count":1,"path":"result.list"}}}""");
            Check(GameAgentWorkspace.FormatDatabaseReply(db.RootElement, "sample").Contains("Saved 1 sectors to result.list"), "Database receipt lost the saved file");
            using var toolError = JsonDocument.Parse("""
                {"content":[{"type":"text","text":"{\"error\":\"XDB version 20 is newer than this reader supports (19). Update the TWXDB Assistant package.\"}"}],"isError":true}
                """);
            Check(GameAgentWorkspace.FormatDatabaseReply(toolError.RootElement, "sample").Contains("Update the TWXDB Assistant package"),
                "MCP text-only tool error hid the database version mismatch.");
            using var countReply = JsonDocument.Parse("""
                {"structuredContent":{"plan":{"aggregate":"count"},"answer":{"game":"sample","entity":"sectors","count":16,"result":16}}}
                """);
            Check(GameAgentWorkspace.FormatDatabaseReply(countReply.RootElement, "sample") == "Found 16 matching sectors.",
                "An aggregate count was displayed as returned rows.");
            var planetCounts = new[]
            {
                (Count: 16, Expected: "You have 16 sectors with planets in them."),
                (Count: 1, Expected: "You have 1 sector with planets in it."),
                (Count: 0, Expected: "You have no sectors with planets in them."),
            };
            foreach (var (count, expected) in planetCounts)
            {
                using var planetCount = JsonDocument.Parse($$"""
                    {"structuredContent":{
                      "plan":{"entity":"sectors","aggregate":"count","where":[{"field":"planet_count","op":">","value":0}]},
                      "answer":{"game":"sample","entity":"sectors","xdb_mtime":"now","count":{{count}},"result":{{count}}}
                    }
                    }
                    """);
                Check(GameAgentWorkspace.FormatDatabaseReply(planetCount.RootElement, "sample") == expected,
                    "Sector count did not describe the registered-planet filter in plain language.");
            }
            using var filteredCount = JsonDocument.Parse("""
                {"structuredContent":{
                  "plan":{"aggregate":"count","source_list":"frontier.list","where":[{"field":"planet_count","op":">","value":0}]},
                  "answer":{"game":"sample","entity":"sectors","count":1,"result":1}
                }}
                """);
            Check(GameAgentWorkspace.FormatDatabaseReply(filteredCount.RootElement, "sample") == "Found 1 matching sector.",
                "A list-scoped planet count was presented as a game-wide total.");
            Check(GameAgentWorkspace.Route("what sectors have 5 or more of my planets in them?").Kind == GameAgentRequestKind.Database,
                "An owned planet count query did not route to TWXDB.");
            const string namedCount = "in sk_l, how many of my sectors have 5 or more of my planets in them?";
            Check(GameAgentWorkspace.Route(namedCount) == new GameAgentRequest(GameAgentRequestKind.Database, namedCount),
                "A game-prefixed question lost its database route or its game qualifier.");
            using var figgedCount = JsonDocument.Parse("""
                {"structuredContent":{"answer":{"op":"planet_sectors","game":"sk_l","minimum":5,"ownership":"mine",
                  "figged_only":true,"total_count":7,"result":7}}}
                """);
            Check(GameAgentWorkspace.FormatDatabaseReply(figgedCount.RootElement, "sk_l") ==
                "The saved database shows 7 figged sectors with at least 5 of your personal or corporate planets.",
                "A count-only answer should state the scope in one sentence.");
            using var planetSectors = JsonDocument.Parse("""
                {"structuredContent":{"answer":{"op":"planet_sectors","game":"sample","minimum":5,"ownership":"mine",
                  "total_count":2,"result":[{"sector":548,"planet_count":6},{"sector":3201,"planet_count":10}]}}}
                """);
            Check(GameAgentWorkspace.FormatDatabaseReply(planetSectors.RootElement, "sample") ==
                "The saved database shows 2 sectors with at least 5 of your personal or corporate planets.\nSector 548 has 6 matching planets.\nSector 3201 has 10 matching planets.",
                "Owned planet sectors did not display their threshold, ownership scope and counts.");
            bool refused = false;
            try { GameAgentWorkspace.FormatDatabaseReply(db.RootElement, "other"); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused, "Cross-game database result was accepted");
        }
        finally { Directory.Delete(root, recursive: true); }
        Console.WriteLine("PASS: Assistant scoped retrieval, local override, log limits, database output and guarded Mombot drafts");

        if (useInstalledAssistant)
        {
            AppPaths.SetConfiguredProgramDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "twx"));
            var reply = await TwxdbAssistantService.QueryAsync("abandoned_stardock_i", "show sector 4961", CancellationToken.None);
            Check(reply.StartsWith("Sector 4961", StringComparison.Ordinal), "Installed MCP lookup returned an unexpected result: " + reply);
            Console.WriteLine("PASS: Assistant C# query path used the installed service and local XDB");
        }
    }

    private static GameAgentContextSnapshot Context(string game = "sample", string prompt = "Citadel", int sector = 12,
        IReadOnlyList<GameAgentEvent>? events = null, IReadOnlyList<GameAgentRunningScriptSnapshot>? scripts = null) =>
        new()
        {
            GameName = game, Connected = true, Host = "local", Port = 23,
            CurrentSector = sector, CurrentPrompt = prompt,
            Bot = new() { NativeMombotRunning = true, AcceptsSelfCommands = true },
            RecentEvents = events ?? [], RunningScripts = scripts ?? [],
        };

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
