using System.Diagnostics;
using System.Text.Json;
using MTC;
using MTC.mombot;

internal static class MombotPlanningEvaluation
{
    internal sealed record Example(string Id, string Area, string Request, string Command, string? Args,
        string TargetKind, int[] Targets, string[] Prompts, bool Ask);

    private sealed record Score(bool Command, bool Flags, bool Targets, bool Prompts, bool Ask)
    {
        public bool Exact => Command && Flags && Targets && Prompts && Ask;
    }

    public static async Task RunAsync(string[] args)
    {
        string root = args.ElementAtOrDefault(0) ?? throw new ArgumentException("Supply the installed Mombot script root.");
        string? model = args.ElementAtOrDefault(1);
        Dictionary<string, string>? replay = model == "--replay"
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(args[2])) : null;
        var bot = new mombotService();
        bot.ApplyConfig(new() { ScriptRoot = Path.GetFullPath(root) });
        var catalog = bot.ReadAssistantCatalog();
        if (catalog.Count == 0) throw new InvalidOperationException("No installed commands were resolved.");
        var examples = JsonSerializer.Deserialize<Example[]>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MombotPlanningHeldOut.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Console.WriteLine($"Installed commands: {catalog.Count}; held-out requests: {examples.Length}");
        var results = new List<(string Area, Score Observer, Score? Model, Score? Grounded, bool Retrieved)>();
        foreach (var item in examples)
        {
            var candidates = GameAgentWorkspace.FindScripts(catalog, item.Request);
            bool retrieved = candidates.Any(candidate => candidate.Command == item.Command);
            string? top = candidates.FirstOrDefault()?.Command;
            // The observer returns help. It produces no arguments, targets or question.
            var observer = top == null ? null : new GameAgentPlan(top, null, "none", [], [], null);
            Score baseline = Grade(item, observer);
            Score? modelScore = null;
            Score? grounded = null;
            if (model != null)
            {
                var request = new GameAgentModelRequest
                {
                    Prompt = item.Request, Context = new(), ScriptReference = GameAgentPlanning.BuildReference(candidates),
                };
                string raw = replay == null ? await CompleteAsync(model, request) : replay[item.Id];
                GameAgentPlan? plan = GameAgentPlanning.ReadDraft(raw, item.Request, candidates);
                modelScore = Grade(item, GameAgentPlanning.ReadDraft(raw, item.Request, candidates,
                    acceptNullClarificationTargets: false));
                grounded = Grade(item, plan == null ? null : GameAgentPlanning.GroundDraft(plan, item.Request));
                Console.WriteLine($"{item.Id} observer={top}; retrieved={retrieved}; model={JsonSerializer.Serialize(modelScore)}");
                Console.WriteLine($"Grounded: {JsonSerializer.Serialize(grounded)}");
                Console.WriteLine(raw);
            }
            else Console.WriteLine($"{item.Id} observer={top}; retrieved={retrieved}");
            results.Add((item.Area, baseline, modelScore, grounded, retrieved));
        }
        Console.WriteLine($"Retrieval candidate recall: {results.Count(row => row.Retrieved)}/{results.Count}");
        Print("Observer", results.Select(row => row.Observer).ToArray());
        if (model != null)
        {
            Print("Model", results.Select(row => row.Model!).ToArray());
            Print("MTC grounded", results.Select(row => row.Grounded!).ToArray());
            foreach (var area in results.GroupBy(row => row.Area))
            {
                Print($"{area.Key} model", area.Select(row => row.Model!).ToArray());
                Print($"{area.Key} grounded", area.Select(row => row.Grounded!).ToArray());
            }
        }
    }

    private static Score Grade(Example expected, GameAgentPlan? plan)
    {
        if (plan == null) return new(false, false, false, false, false);
        bool asks = !string.IsNullOrWhiteSpace(plan.Question) && plan.Arguments == null;
        return new(
            expected.Command == plan.Command,
            expected.Ask ? asks : expected.Args != null && plan.Arguments != null &&
                NormalizeArguments(expected.Command, expected.Args).SequenceEqual(NormalizeArguments(expected.Command, plan.Arguments)),
            expected.TargetKind == plan.TargetKind && expected.Targets.SequenceEqual(plan.Targets),
            expected.Prompts.SequenceEqual(plan.Prompts),
            expected.Ask ? asks : plan.Question == null && plan.Arguments != null);
    }

    private static IEnumerable<string> NormalizeArguments(string command, string args)
    {
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word =>
            word.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? "file:" + word[5..] :
            word.StartsWith("names:", StringComparison.OrdinalIgnoreCase) ? "names:" + word[6..] :
            word.ToLowerInvariant()).ToArray();
        int positionals = command switch
        {
            "makeports" => 0,
            "twarp" or "pwarp" or "mow" => 1,
            "pmgr" when words.FirstOrDefault() == "fill" => 3,
            "pmgr" => 1,
            "colo" => 2,
            "buy" when words.FirstOrDefault() == "fig" => 2,
            "buy" => 3,
            _ => words.Length,
        };
        return words.Take(positionals).Concat(words.Skip(positionals).Order(StringComparer.Ordinal));
    }

    private static void Print(string label, IReadOnlyList<Score> scores)
    {
        Console.WriteLine($"{label} ({scores.Count}): command={scores.Count(x => x.Command)}, flags={scores.Count(x => x.Flags)}, " +
            $"targets={scores.Count(x => x.Targets)}, prompts={scores.Count(x => x.Prompts)}, " +
            $"ask={scores.Count(x => x.Ask)}, exact={scores.Count(x => x.Exact)}");
    }

    private static async Task<string> CompleteAsync(string model, GameAgentModelRequest request)
    {
        // llama-completion runs isolated requests on CPU without a listening socket.
        string messages = $"<|im_start|>system\n{GameAgentProviders.BuildSystemPrompt(request)}<|im_end|>\n" +
            $"<|im_start|>user\n{GameAgentProviders.BuildUserPrompt(request)}<|im_end|>\n" +
            "<|im_start|>assistant\n<think>\n\n</think>\n\n";
        var start = new ProcessStartInfo("llama-completion")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (string arg in new[] { "-m", model, "--device", "none", "--no-op-offload", "--no-kv-offload",
            "-ngl", "0", "-c", "6144", "-t", "8", "-tb", "8", "--no-conversation", "--simple-io", "--no-warmup",
            "--no-display-prompt", "--temp", "0", "-n", "240", "-p", messages })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start llama-completion.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw new TimeoutException("Local model evaluation timed out.");
        }
        if (process.ExitCode != 0) throw new InvalidOperationException(await stderr);
        return (await stdout).Replace(" [end of text]", "", StringComparison.Ordinal).Trim();
    }
}
