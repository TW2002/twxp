using MTC;

internal static class MombotWorkflowTests
{
    private static readonly int[] PlanetIds = [51, 70, 104, 219, 301];
    private static readonly int[] PortSectors = [531, 748];

    public static async Task RunAsync()
    {
        var game = new Fixture();
        string request = "Bring colonists to planets 51, 70, 104, 219 and 301, in order. Speed mode, 3 cycles per planet.";
        var candidates = new[] { new GameAgentScriptInfo("colo", "colo.cts", "Speed mode uses a cycle count.") };
        var draft = GameAgentPlanning.ReadDraft(
            """{"command":"colo","args":"s 3 51 70 104 219 301","targetKind":"planet","targets":[51,70,104,219,301],"question":null}""",
            request, candidates);
        var plan = draft == null ? null : GameAgentPlanning.GroundDraft(draft, request);
        Check(plan?.CommandLine == "colo s 3" && plan.Targets.SequenceEqual(PlanetIds), "Draft confused target IDs and cycle limit.");
        var receipts = await GameAgentWorkflow.ColonizeAsync(game, game.Session, PlanetIds, "s", 3, default);
        Check(receipts.Count == 5 && game.Commands.All(command => command == "colo s 3"), "Cycle limit did not stay bound to each planet.");
        Check(game.Trace.SequenceEqual(PlanetIds.SelectMany(id => new[] { $"land {id}", $"dispatch {id}", $"verified {id}" })),
            "Next landing began before the previous target was verified.");
        Console.WriteLine("PASS: " + string.Join(" ", receipts));

        game = new Fixture();
        await Refuse(() => GameAgentWorkflow.ColonizeAsync(game, new object(), PlanetIds, "s", 3, default));
        Check(game.Trace.Count == 0, "Unapproved session received gameplay input.");
        game = new Fixture { UnownedPlanet = 219 };
        await Refuse(() => GameAgentWorkflow.ColonizeAsync(game, game.Session, PlanetIds, "s", 3, default));
        Check(game.Trace.Count == 0, "An unowned target did not block the plan.");
        game = new Fixture { WrongLanding = true };
        await Refuse(() => GameAgentWorkflow.ColonizeAsync(game, game.Session, PlanetIds, "s", 3, default));
        Check(game.Commands.Count == 0, "The runner dispatched after landing on the wrong planet.");
        game = new Fixture { StopOnlyAt = 70 };
        await Refuse(() => GameAgentWorkflow.ColonizeAsync(game, game.Session, PlanetIds, "s", 3, default));
        Check(game.Trace.SequenceEqual(new[] { "land 51", "dispatch 51", "verified 51", "land 70", "dispatch 70" }),
            "The runner continued after a stop without verified work.");

        game = new Fixture();
        var portPlan = GameAgentPlanning.ReadDraft(
            """{"command":"makeports","args":"file:rim.list type:ssb p","targetKind":"none","targets":[],"question":null}""",
            "Build SSB ports from rim.list, using resident owned planets only.",
            [new("makeports", "local/modes/resource/makeports.cts", "Resident-owned planets only.")]);
        string portReceipt = await GameAgentWorkflow.BuildPortsAsync(game, game.Session, PortSectors, "rim.list", "ssb", default);
        Check(game.Commands.Single() == portPlan?.CommandLine, "Port builder did not use the approved list, type and p flag.");
        Console.WriteLine("PASS: " + portReceipt);

        game = new Fixture();
        await Refuse(() => GameAgentWorkflow.BuildPortsAsync(game, game.Session, PortSectors.Reverse().ToArray(), "rim.list", "ssb", default));
        Check(game.Commands.Count == 0, "A mismatched sector list dispatched.");
        game = new Fixture { BadPort = true };
        await Refuse(() => GameAgentWorkflow.BuildPortsAsync(game, game.Session, PortSectors, "rim.list", "ssb", default));
        Check(game.Commands.Count == 1, "The bad-port case did not reach postcondition checking.");
        game = new Fixture { WrongReceipt = true };
        await Refuse(() => GameAgentWorkflow.BuildPortsAsync(game, game.Session, PortSectors, "rim.list", "ssb", default));
        Console.WriteLine("PASS: workflow rejected cross-session, unowned, wrong-landing, stop-only, file-scope and bad-port evidence.");
    }

    private static async Task Refuse(Func<Task> run)
    {
        try { await run(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Unverified workflow unexpectedly completed.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private sealed class Fixture : IGameAgentWorkflowTransport
    {
        public object Session { get; } = new();
        public int StopOnlyAt { get; init; }
        public int UnownedPlanet { get; init; }
        public bool WrongLanding { get; init; }
        public bool BadPort { get; init; }
        public bool WrongReceipt { get; init; }
        public List<string> Trace { get; } = [];
        public List<string> Commands { get; } = [];

        private readonly Dictionary<int, GameAgentWorkflowPlanet> _planets =
            PlanetIds.ToDictionary(id => id, _ => new GameAgentWorkflowPlanet(85, true, 100));
        private readonly Dictionary<int, GameAgentWorkflowPort> _ports =
            PortSectors.ToDictionary(id => id, _ => new GameAgentWorkflowPort(null, true));
        private int _landedPlanet = PlanetIds[0];
        private string _prompt = "Citadel";

        public GameAgentWorkflowState ReadState() => new(Session, _prompt, 85, _landedPlanet,
            _planets.ToDictionary(kv => kv.Key, kv => kv.Key == UnownedPlanet ? kv.Value with { Owned = false } : kv.Value),
            new Dictionary<int, GameAgentWorkflowPort>(_ports));

        public IReadOnlyList<int> ReadSectorList(string file) => file == "rim.list" ? PortSectors : [];

        public Task<GameAgentWorkflowState> LandAsync(object session, int sector, int registry, CancellationToken cancellationToken)
        {
            Check(ReferenceEquals(session, Session) && sector == 85, "Landing escaped the fixture session and sector.");
            Trace.Add($"land {registry}");
            _landedPlanet = WrongLanding ? 104 : registry;
            _prompt = "Planet";
            return Task.FromResult(ReadState());
        }

        public GameAgentWorkflowRun Dispatch(GameAgentWorkflowState expected, string command)
        {
            Check(ReferenceEquals(expected.Session, Session) && expected.LandedPlanet == _landedPlanet && expected.Prompt == _prompt,
                "Dispatch did not use the ready prompt and landed planet.");
            Trace.Add($"dispatch {_landedPlanet}");
            Commands.Add(command);
            return new(Guid.NewGuid(), command);
        }

        public Task<GameAgentWorkflowObservation> ObserveAsync(GameAgentWorkflowRun run, CancellationToken cancellationToken)
        {
            if (run.CommandLine.StartsWith("makeports ", StringComparison.Ordinal))
            {
                foreach (int sector in PortSectors)
                    _ports[sector] = new(BadPort && sector == PortSectors[^1] ? "sbb" : "ssb", true);
                return Task.FromResult(new GameAgentWorkflowObservation(
                    WrongReceipt ? run with { Id = Guid.NewGuid() } : run, ReadState(), true, ["Made 2 ports"], 0));
            }

            if (_landedPlanet == StopOnlyAt)
                return Task.FromResult(new GameAgentWorkflowObservation(run, ReadState(), true, [], 0));

            var planet = _planets[_landedPlanet];
            _planets[_landedPlanet] = planet with { Colonists = planet.Colonists + 42 };
            Trace.Add($"verified {_landedPlanet}");
            return Task.FromResult(new GameAgentWorkflowObservation(run, ReadState(), true,
                ["The Colonists disembark.", "The Colonists disembark.", "The Colonists disembark."], 3));
        }
    }
}
