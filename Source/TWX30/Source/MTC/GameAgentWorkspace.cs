using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using TWXProxy.Core;

namespace MTC;

internal enum GameAgentRequestKind { Ask, FollowUp, History, Plan, ShipStatus, Database, GameLog, DebugLog, Script, Run, Catalog }

internal sealed record GameAgentRequest(GameAgentRequestKind Kind, string Text);
internal enum GameAgentLogOperation { Search, Count, Distinct, Sum }
internal sealed record GameAgentLogQuery(IReadOnlyList<string> Terms, DateOnly? From, DateOnly? Through,
    GameAgentLogOperation Operation = GameAgentLogOperation.Search, int Offset = 0, string? Before = null, string? After = null);
internal sealed record GameAgentScriptInfo(string Command, string Source, string Help);
internal sealed record GameAgentScriptApproval(string Command, string Source, GameAgentContextSnapshot Context, object? Connection, int SectorTarget = 0);

internal static class GameAgentWorkspace
{
    private const int MaxLogBytes = 256 * 1024;
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
    private static readonly EnumerationOptions CatalogOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    public static GameAgentRequest Route(string input)
    {
        input = input.Trim();
        foreach (var (prefix, kind) in new (string, GameAgentRequestKind)[]
        {
            ("/debug", GameAgentRequestKind.DebugLog), ("/log", GameAgentRequestKind.GameLog),
            ("/script", GameAgentRequestKind.Script), ("/db", GameAgentRequestKind.Database),
            ("/run", GameAgentRequestKind.Run), ("/commands", GameAgentRequestKind.Catalog),
            ("run mombot", GameAgentRequestKind.Run),
            ("script help", GameAgentRequestKind.Script),
        })
        {
            if (input.Equals(prefix, StringComparison.OrdinalIgnoreCase) || input.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase))
                return new(kind, input[prefix.Length..].Trim());
        }

        string lower = input.ToLowerInvariant();
        if (lower is "list scripts" or "list commands" or "show available scripts" or "show available commands")
            return new(GameAgentRequestKind.Catalog, "");
        if (lower.StartsWith("what does ") && lower.EndsWith(" do?"))
        {
            string name = input[10..^4].Trim();
            if (name.EndsWith(" script", StringComparison.OrdinalIgnoreCase)) name = name[..^7].Trim();
            if (IsCommandName(name)) return new(GameAgentRequestKind.Script, name);
        }
        if (lower is "show the game log" or "show game log" or "show the latest game log")
            return new(GameAgentRequestKind.GameLog, "");
        if (lower is "show the debug log" or "show debug log" or "show the latest debug log")
            return new(GameAgentRequestKind.DebugLog, "");
        string status = lower.TrimEnd('?', '.', '!') switch
        {
            "where am i" or "what sector am i in" or "what is my current sector" => "sector",
            "what prompt am i at" or "what is my current prompt" => "prompt",
            "how many credits do i have" or "how much money do i have" => "credits",
            "how many fighters do i have" or "how many fighters are on my ship" => "fighters",
            "how many shields do i have" or "how many shields are on my ship" => "shields",
            "how many empty holds do i have" or "how many free holds do i have" => "holds",
            _ => "",
        };
        if (status.Length != 0)
            return new(GameAgentRequestKind.ShipStatus, status);
        // Classify the question after a leading game qualifier. TWXDB still
        // receives the original text so it can check the named game.
        string question = lower;
        int qualifierEnd = lower.IndexOf(',');
        if ((lower.StartsWith("in ", StringComparison.Ordinal) || lower.StartsWith("at ", StringComparison.Ordinal)) &&
            qualifierEnd > 3)
            question = lower[(qualifierEnd + 1)..].TrimStart();

        if (IsActionRequest(question))
            return new(GameAgentRequestKind.Plan, input);

        var words = Words(question).ToArray();
        if (words.Any(word => word is "those" or "these" or "aforementioned") ||
            question.Contains("of them", StringComparison.Ordinal) ||
            question.Contains("of the same", StringComparison.Ordinal))
            return new(GameAgentRequestKind.FollowUp, input);
        string dateSuffix = question.TrimEnd('?', '.', '!');
        bool dated = dateSuffix.Length >= 10 && DateOnly.TryParseExact(dateSuffix[^10..], "yyyy-MM-dd", out _);
        if (dated || words.Any(word => word is "yesterday" or "earlier" or "previous") ||
            (words.Contains("today") && words.Any(word => word is "sold" or "sale" or "bust" or "made" or "happened")) ||
            question.Contains("so far", StringComparison.Ordinal))
            return new(GameAgentRequestKind.History, input);
        bool databaseTerms = words.Any(word => word is
            "sector" or "port" or "planet" or "fighter" or "armid" or "limpet" or "deadend" or "msl" or
            "trader" or "ship" or "stardock" or "rylo" or "centauri" or "route" or "hop");
        if (databaseTerms && !words.Any(word => word is "script" or "command" or "mombot") &&
            (question.StartsWith("how many ") || question.StartsWith("how much ") || question.StartsWith("which ") ||
             question.StartsWith("what sectors ") || question.StartsWith("what sector is ") ||
             question.StartsWith("what port is ") || question.StartsWith("what is ") ||
             question.StartsWith("what are ") || question.StartsWith("what's the ") ||
             question.StartsWith("where is ") || question.StartsWith("is there a port ") || question.StartsWith("does the port ") ||
             question.StartsWith("does port ") || question.StartsWith("give me ") || question.StartsWith("list ") ||
             question.StartsWith("show ") || question.StartsWith("get ") || question.StartsWith("please ") ||
             question.StartsWith("using the twxdb tool, ")))
            return new(GameAgentRequestKind.Database, input);
        return new(GameAgentRequestKind.Ask, input);
    }

    private static bool IsActionRequest(string question)
    {
        if (question.StartsWith("please ", StringComparison.Ordinal))
            question = question["please ".Length..];
        foreach (string prefix in new[] { "can you ", "could you ", "would you ", "will you " })
        {
            if (!question.StartsWith(prefix, StringComparison.Ordinal)) continue;
            question = question[prefix.Length..];
            break;
        }
        if (question.StartsWith("please ", StringComparison.Ordinal))
            question = question["please ".Length..];

        string verb = question.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return verb is
            "run" or "execute" or "start" or "launch" or "plan" or
            "use" or "move" or "warp" or "transwarp" or "mow" or "land" or
            "buy" or "sell" or "trade" or "collect" or "transfer" or "make" or
            "bring" or "fill" or "survey" or "scan" or "colonize" or "upgrade" or
            "build" or "construct" or "create";
    }

    public static bool IsCommandName(string name)
        => name.Length is > 0 and <= 48 && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-');

    public static bool TrySplitCommand(string line, out string name, out string arguments)
    {
        name = arguments = "";
        if (line.Length > 512 || line.Any(ch => ch is < ' ' or > '~' or '|'))
            return false;
        line = line.Trim();
        int split = line.IndexOf(' ');
        name = (split < 0 ? line : line[..split]).ToLowerInvariant();
        arguments = split < 0 ? "" : line[(split + 1)..].Trim();
        return IsCommandName(name);
    }

    public static string? ValidateExecution(GameAgentScriptApproval request, GameAgentContextSnapshot current)
    {
        var expected = request.Context;
        if (!current.Connected || !current.Bot.NativeMombotRunning || !current.Bot.AcceptsSelfCommands)
            return "Connect the game and start native Mombot before running a script.";
        if (current.RunningScripts.Any(script => !script.IsSystemScript && !script.IsBot))
            return "Another script is running. Wait for it to finish before launching a script from MTC Assistant.";
        if (current.CurrentPrompt is not ("Command" or "Planet" or "Citadel"))
            return "Return to a Command, Planet, or Citadel prompt before running a script.";
        if (!string.Equals(expected.GameName, current.GameName, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(expected.Host, current.Host, StringComparison.OrdinalIgnoreCase) ||
            expected.Port != current.Port || expected.CurrentSector != current.CurrentSector ||
            !string.Equals(expected.CurrentPrompt, current.CurrentPrompt, StringComparison.Ordinal) ||
            LastPromptOrInput(expected) != LastPromptOrInput(current))
            return "The game state changed after the preview. Request the command again.";
        if (!TrySplitCommand(request.Command, out string name, out string args))
            return "Enter one installed Mombot command on a single line.";

        if (args.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 8)
            return "Mombot accepts at most eight argument words.";
        if (request.SectorTarget != 0 && (current.SectorLimit <= 0 || request.SectorTarget > current.SectorLimit ||
            request.SectorTarget == current.CurrentSector))
            return "The destination could not be verified in this game.";

        string[] allowedPrompts = GameAgentPlanning.StartingPrompts(name, args);
        if (allowedPrompts.Length > 0 && !allowedPrompts.Contains(current.CurrentPrompt, StringComparer.Ordinal))
            return $"Start {name} at a {string.Join(" or ", allowedPrompts)} prompt.";
        if (name == "colo" && !IsColoSyntax(args))
            return "Use colo with a mode (s, m, t, r, or p), at most one number, and supported switches. Planet IDs are not arguments.";
        return null;
    }

    private static DateTimeOffset? LastPromptOrInput(GameAgentContextSnapshot context)
        => context.RecentEvents.LastOrDefault(evt => evt.Kind is GameAgentEventKind.ServerPrompt or GameAgentEventKind.ClientInput)?.Timestamp;

    internal static bool IsColoSyntax(string args)
    {
        var words = args.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words[0] is not ("s" or "m" or "t" or "r" or "p"))
            return false;
        int numeric = 0;
        foreach (string option in words.Skip(1))
        {
            if (option.All(char.IsAsciiDigit))
            {
                if (++numeric > 1 || !int.TryParse(option, out _)) return false;
            }
            else if (option is not ("b" or "t" or "f" or "allore") &&
                !(option.StartsWith("c:", StringComparison.Ordinal) && int.TryParse(option.AsSpan(2), out int camo) && camo >= 0))
                return false;
        }
        return words[0] != "r" || numeric == 1;
    }

    public static bool RefersToLandedPlanet(string input)
    {
        string text = input.ToLowerInvariant().Replace('\u2019', '\'');
        return !text.Contains("planets", StringComparison.Ordinal) &&
            (text.Contains("this planet", StringComparison.Ordinal) ||
             text.Contains("current planet", StringComparison.Ordinal) ||
             text.Contains("planet i'm on", StringComparison.Ordinal) ||
             text.Contains("landed planet", StringComparison.Ordinal));
    }

    public static string ReadLog(string logDir, string game, bool debug, string search)
    {
        if (string.IsNullOrWhiteSpace(game) || SharedPaths.SanitizeFileComponent(game) != game || !Directory.Exists(logDir))
            return "No log is available for this game.";
        string? path = debug ? Path.Combine(logDir, game + "_debug.log") :
            Directory.EnumerateFiles(logDir, "*.log")
                .Where(file => IsGameLog(Path.GetFileName(file), game))
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
                .FirstOrDefault();
        if (path == null || !IsRegularFile(path))
            return $"No {(debug ? "debug" : "game")} log was found for {game}.";
        using var stream = OpenRead(path);
        long length = stream.Length;
        byte[] buffer = new byte[Math.Min(MaxLogBytes, length)];
        stream.Seek(length - buffer.Length, SeekOrigin.Begin);
        int bytesRead = stream.ReadAtLeast(buffer, buffer.Length, false);
        int start = 0;
        if (length > buffer.Length)
        {
            int newline = Array.IndexOf(buffer, (byte)'\n', 0, bytesRead);
            start = newline < 0 ? bytesRead : newline + 1;
        }
        string tail;
        try { tail = StrictUtf8.GetString(buffer, start, bytesRead - start); }
        catch (DecoderFallbackException) { tail = Encoding.Latin1.GetString(buffer, start, bytesRead - start); }
        using var reader = new StringReader(tail.TrimStart('\uFEFF'));
        var result = new Queue<string>();
        int limit = search.Length == 0 ? 24 : 12;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = AnsiCodes.NormalizeTerminalText(line).Trim();
            if (line.Length == 0 || (search.Length > 0 && !line.Contains(search, StringComparison.OrdinalIgnoreCase)))
                continue;
            result.Enqueue(line.Length > 240 ? line[..240] + "..." : line);
            if (result.Count > limit) result.Dequeue();
        }
        return result.Count == 0
            ? $"No matching lines in the last {MaxLogBytes / 1024} KiB of {Path.GetFileName(path)}."
            : $"{Path.GetFileName(path)} (latest {result.Count} {(search.Length == 0 ? "lines" : "matches")})\n" + string.Join("\n", result);
    }

    private static bool IsGameLog(string name, string game)
        => name.Length == 11 + game.Length + 4 && name[10] == ' ' &&
           DateOnly.TryParseExact(name.AsSpan(0, 10), "yyyy-MM-dd", out _) &&
           name[11..].Equals(game + ".log", StringComparison.OrdinalIgnoreCase);

    internal static string QueryGameLogs(string logDir, string game, GameAgentLogQuery query, CancellationToken token,
        Func<string, IReadOnlyCollection<string>, string?>? saveValues = null)
    {
        if (string.IsNullOrWhiteSpace(game) || SharedPaths.SanitizeFileComponent(game) != game ||
            !Directory.Exists(logDir))
            return "No game log is available for the selected game.";

        var files = Directory.EnumerateFiles(logDir, "*.log")
            .Where(path => IsGameLog(Path.GetFileName(path), game) && IsRegularFile(path))
            .Select(path => (Path: path, Day: DateOnly.ParseExact(Path.GetFileName(path)[..10], "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture)))
            .Where(file => (query.From == null || file.Day >= query.From) &&
                           (query.Through == null || file.Day <= query.Through))
            .OrderByDescending(file => file.Day);
        var selected = (query.From == null && query.Through == null ? files.Take(2) : files)
            .Reverse().ToArray();
        if (selected.Length == 0) return $"No saved game logs matched the date range for {game}.";

        const int pageSize = 40;
        long matches = 0, skipped = 0;
        decimal sum = 0;
        var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var page = new List<string>();
        foreach (var (path, _) in selected)
        {
            token.ThrowIfCancellationRequested();
            using var reader = new StreamReader(OpenRead(path));
            string filename = Path.GetFileName(path);
            while (reader.ReadLine() is { } line)
            {
                token.ThrowIfCancellationRequested();
                if (line.Length == 0 || !query.Terms.All(term => line.Contains(term, StringComparison.OrdinalIgnoreCase)))
                    continue;
                matches++;
                switch (query.Operation)
                {
                    case GameAgentLogOperation.Search:
                        if (matches > query.Offset && page.Count < pageSize)
                        {
                            string excerpt = AnsiCodes.NormalizeTerminalText(line).Trim();
                            page.Add($"[{filename}] " + (excerpt.Length <= 500 ? excerpt : excerpt[..500] + "…"));
                        }
                        break;
                    case GameAgentLogOperation.Distinct:
                    case GameAgentLogOperation.Sum:
                        if (!TryExtractLogValue(line, query, out string value))
                            skipped++;
                        else if (query.Operation == GameAgentLogOperation.Distinct)
                            distinct.Add(value);
                        else if (decimal.TryParse(value, System.Globalization.NumberStyles.Number,
                            System.Globalization.CultureInfo.InvariantCulture, out decimal amount))
                            sum += amount;
                        else
                            skipped++;
                        break;
                }
            }
        }

        string sources = string.Join(", ", selected.Select(file => Path.GetFileName(file.Path)));
        var result = new StringBuilder($"Selected game: {game}. Scanned complete files: {sources}. Matching lines: {matches}.");
        switch (query.Operation)
        {
            case GameAgentLogOperation.Distinct:
                result.Append($" Distinct extracted values: {distinct.Count}.");
                string provenance = $"Log distinct values for terms [{string.Join(", ", query.Terms)}], extracted between " +
                    $"{query.Before} and {query.After}. Sources: {sources}. Skipped lines: {skipped}.";
                if (saveValues?.Invoke(provenance, distinct) is { } id)
                    result.Append($" Reusable result ID: {id}.");

                break;
            case GameAgentLogOperation.Sum:
                result.Append($" Sum of extracted values: {sum.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
                break;
            case GameAgentLogOperation.Search:
                long next = (long)query.Offset + page.Count;
                result.Append($" Returned {page.Count} lines in chronological order from offset {query.Offset}.");
                if (next < matches && page.Count > 0) result.Append($" Next offset: {next}.");
                foreach (string excerpt in page) result.Append('\n').Append(excerpt);
                break;
        }
        if (skipped > 0)
            result.Append($" Skipped {skipped} matching lines without a usable extracted value.");
        return result.ToString();
    }

    private static bool TryExtractLogValue(string line, GameAgentLogQuery query, out string value)
    {
        value = "";
        int before = line.IndexOf(query.Before!, StringComparison.OrdinalIgnoreCase);
        if (before < 0) return false;
        int start = before + query.Before!.Length;
        int end = line.IndexOf(query.After!, start, StringComparison.OrdinalIgnoreCase);
        if (end <= start) return false;
        value = line[start..end].Trim();
        return value.Length > 0;
    }

    internal static IReadOnlyList<string> DiscoverCommandNames(string root)
    {
        if (!Directory.Exists(root)) return [];
        var names = mombot.mombotCatalog.InitialCommands.Select(spec => spec.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in new[] { "local", "preload", "modes", "commands", "daemons" })
        {
            string directory = ResolveDirectory(root, folder);
            if (!Directory.Exists(directory)) continue;
            foreach (string path in Directory.EnumerateFiles(directory, "*", CatalogOptions))
            {
                if (!Path.GetExtension(path).Equals(".cts", StringComparison.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileNameWithoutExtension(path).TrimStart('_');
                if (IsCommandName(name)) names.Add(name.ToLowerInvariant());
            }
        }
        return names.Order(StringComparer.Ordinal).ToArray();
    }

    public static GameAgentScriptInfo Describe(string root, string command, string path)
    {
        string source = Path.ChangeExtension(path, ".ts");
        string[] lines = ReadPrefix(source, 12 * 1024).Split('\n');
        var help = lines.Where(line => line.Contains("$help~help[", StringComparison.OrdinalIgnoreCase))
            .Select(line =>
            {
                int start = line.IndexOf('"'), end = line.LastIndexOf('"');
                return start >= 0 && end > start ? line[(start + 1)..end].Trim() : "";
            }).Where(line => line.Length > 0).Take(80);
        string details = string.Join("\n", help);
        if (details.Length == 0)
            details = AnsiCodes.NormalizeTerminalText(ReadPrefix(Path.Combine(ResolveDirectory(root, "help"), command + ".txt"), 4096)).Trim();
        if (details.Length == 0 && mombot.mombotCatalog.TryGetCommandSpec(command, out var spec))
            details = spec?.Description ?? "";
        return new(command, path, details);
    }

    public static string ReadSourceExcerpt(GameAgentScriptInfo script)
    {
        if (script.Source.Length == 0) return "";
        string source = Path.ChangeExtension(script.Source, ".ts");
        string text = ReadPrefix(source, 3200).Trim();
        return text.Length == 0 ? "Source is not installed alongside this compiled script."
            : Path.GetFileName(source) + " (opening excerpt)\n" + text;
    }

    private static string ResolveDirectory(string root, string name)
    {
        string path = Path.Combine(root, name);
        if (Directory.Exists(path)) return path;
        return Directory.EnumerateDirectories(root).FirstOrDefault(candidate =>
            Path.GetFileName(candidate).Equals(name, StringComparison.OrdinalIgnoreCase)) ?? path;
    }

    private static FileStream OpenRead(string path) => File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static bool IsRegularFile(string path)
        => File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    private static string ReadPrefix(string path, int limit)
    {
        if (!IsRegularFile(path)) return "";
        using var reader = new StreamReader(OpenRead(path), Encoding.Latin1);
        char[] buffer = new char[limit];
        int count = reader.ReadBlock(buffer, 0, buffer.Length);
        return new string(buffer, 0, count);
    }

    public static IReadOnlyList<GameAgentScriptInfo> FindScripts(IReadOnlyList<GameAgentScriptInfo> scripts, string input)
    {
        var terms = Words(input).Where(word => word.Length > 2 && !SearchStopWords.Contains(word))
            .ToHashSet(StringComparer.Ordinal);
        if (terms.Count == 0) return [];

        var entries = scripts.Select(script => (
            Script: script,
            Name: Words(script.Command).ToHashSet(),
            Help: Words(script.Help).ToHashSet(),
            Intent: Words(GameAgentPlanning.IntentTerms(script.Command)).ToHashSet())).ToArray();
        var weights = terms.ToDictionary(term => term,
            term => Math.Log(1 + (double)entries.Length /
                (1 + entries.Count(entry => entry.Help.Contains(term) || entry.Intent.Contains(term)))));
        return entries.Select(entry => (entry.Script, Score: terms.Sum(term => weights[term] *
                ((entry.Name.Contains(term) ? 10 : 0) + (entry.Intent.Contains(term) ? 3 : 0) +
                 (entry.Help.Contains(term) ? 1 : 0)))))
            .Where(entry => entry.Score > 0)
            .OrderByDescending(entry => entry.Score).ThenBy(entry => entry.Script.Command, StringComparer.Ordinal)
            .Take(8).Select(entry => entry.Script).ToArray();
    }

    private static readonly HashSet<string> SearchStopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "thi", "these", "from", "with", "you", "can", "how", "what",
        "run", "use", "using", "then", "after", "only", "each", "into", "here", "when", "them",
    };

    private static IEnumerable<string> Words(string text)
    {
        var word = new StringBuilder();
        foreach (char ch in text)
        {
            if (char.IsAsciiLetterOrDigit(ch)) word.Append(char.ToLowerInvariant(ch));
            else if (word.Length > 0) { yield return Stem(word.ToString()); word.Clear(); }
        }
        if (word.Length > 0) yield return Stem(word.ToString());
    }

    private static string Stem(string word)
        => word switch
        {
            "colonize" or "colonise" or "colonists" or "colonist" or "colos" or "colonization" => "colo",
            "buying" or "buys" => "buy",
            "construct" or "construction" or "building" or "built" => "build",
            "transwarp" or "transwarps" => "twarp",
            _ when word.Length > 3 && word.EndsWith('s') => word[..^1],
            _ => word,
        };

    public static string FormatDatabaseReply(JsonElement result, string game)
    {
        if (result.TryGetProperty("isError", out var error) && error.ValueKind == JsonValueKind.True)
            return ReadDatabaseError(result);
        if (!result.TryGetProperty("structuredContent", out var payload) || payload.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("TWXDB Assistant did not return structured results.");
        if (payload.TryGetProperty("answer", out var unsupported) && unsupported.TryGetProperty("op", out var op) &&
            op.GetString() == "unsupported")
            return unsupported.TryGetProperty("reason", out var reason) ? reason.GetString() ?? "Unsupported question." : "Unsupported question.";
        if (!payload.TryGetProperty("answer", out var answer) || !answer.TryGetProperty("game", out var answerGame) ||
            !string.Equals(answerGame.GetString(), game, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("TWXDB Assistant returned results for a different game or did not identify the game.");
        if (HasJsonString(payload, "answer_format", "display") &&
            payload.TryGetProperty("answer_text", out var rendered) && rendered.ValueKind == JsonValueKind.String &&
            rendered.GetString() is { Length: > 0 } reply)
            return reply;
        if (HasJsonString(answer, "op", "planet_sectors"))
        {
            var planetSectors = FormatPlanetSectors(answer);
            AppendDatabaseSavedFile(planetSectors, payload);
            return planetSectors.ToString();
        }

        if (payload.TryGetProperty("plan", out var plan) && plan.ValueKind == JsonValueKind.Object &&
            HasJsonString(plan, "aggregate", "count") &&
            answer.TryGetProperty("result", out var total) && total.ValueKind == JsonValueKind.Number &&
            total.TryGetInt64(out long matches) && matches >= 0 &&
            answer.TryGetProperty("entity", out var entity) && entity.ValueKind == JsonValueKind.String)
            return FormatDatabaseCount(plan, entity.GetString()!, matches);

        if (HasJsonString(answer, "op", "path"))
        {
            var path = new StringBuilder(FormatDatabasePath(answer));
            AppendDatabaseSavedFile(path, payload);
            return path.ToString();
        }

        if (answer.TryGetProperty("result", out var rows) && rows.ValueKind == JsonValueKind.Array &&
            answer.TryGetProperty("entity", out var rowEntity) && rowEntity.ValueKind == JsonValueKind.String)
        {
            var results = FormatDatabaseRows(answer, rows, rowEntity.GetString()!, plan);
            AppendDatabaseSavedFile(results, payload);
            return results.ToString();
        }

        var text = new StringBuilder();
        AppendDatabaseSavedFile(text, payload);
        if (answer.TryGetProperty("result", out var value))
            text.AppendLine().Append(value);
        return text.ToString().TrimStart();
    }

    private static string FormatDatabasePath(JsonElement answer)
    {
        int from = answer.GetProperty("from").GetInt32(), to = answer.GetProperty("to").GetInt32();
        if (!answer.GetProperty("found").GetBoolean())
            return $"The saved database has no recorded route from sector {from} to sector {to}.";
        int hops = answer.GetProperty("hops").GetInt32();
        string unit = hops == 1 ? "hop" : "hops";
        return $"Sector {to} is {hops:N0} {unit} from sector {from} on the recorded route. " +
            string.Join(" → ", answer.GetProperty("route").EnumerateArray()) + ".";
    }

    private static StringBuilder FormatDatabaseRows(JsonElement answer, JsonElement rows, string entity, JsonElement plan)
    {
        if (entity == "planets" && plan.ValueKind == JsonValueKind.Object &&
            plan.TryGetProperty("distinct", out var distinct) && distinct.ValueKind == JsonValueKind.True &&
            plan.TryGetProperty("select", out var selection) && selection.ValueKind == JsonValueKind.Array &&
            selection.GetArrayLength() == 1 && selection[0].ValueEquals("sector"))
            entity = "sectors";

        if (rows.GetArrayLength() == 0)
        {
            if (TryGetDatabaseTarget(plan, "sector", out int target))
            {
                if (entity == "ports") return new($"The saved database shows no port in sector {target}.");
                return new($"The saved database has no matching {entity} in sector {target}.");
            }
            if (entity == "planets" && TryGetDatabaseTarget(plan, "id", out int missing))
                return new($"Planet #{missing} is missing from the saved database.");
            return new($"The saved database has no matching {entity}.");
        }

        int shown = Math.Min(30, rows.GetArrayLength());
        int total = answer.TryGetProperty("total_count", out var size) ? size.GetInt32() : rows.GetArrayLength();
        var text = new StringBuilder();
        if (total > 1)
            text.AppendLine($"The saved database shows {total:N0} matching {entity}.");
        foreach (var row in rows.EnumerateArray().Take(shown))
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                text.AppendLine(FormatDatabaseValue(row) + ".");
                continue;
            }
            if (FormatDatabaseFact(row, entity, plan) is { } fact)
            {
                text.AppendLine(fact);
                continue;
            }

            string subject = entity == "planets" && row.TryGetProperty("id", out var planet) ? $"Planet #{planet}" :
                row.TryGetProperty("sector", out var sector) ? $"Sector {sector}" : "Record";
            var fields = row.EnumerateObject().Where(field => field.Name is not ("entity" or "sector" or "id") &&
                (entity != "header" || field.Name is not ("password" or "login_name" or "login_script" or "path"))).ToArray();
            if (entity == "planets" && row.TryGetProperty("id", out _) && row.TryGetProperty("sector", out sector))
            {
                subject += sector.TryGetInt32(out int number) && number > 0
                    ? $" is recorded in sector {number}" : " has no recorded sector";
            }

            if (fields.Length == 0)
                text.AppendLine(subject + ".");
            else
                text.AppendLine(subject + " — " + string.Join(", ", fields.Select(field =>
                    $"{DatabaseFieldLabel(field.Name)}: {FormatDatabaseValue(field.Value)}")) + ".");
        }
        if (shown < total)
            text.AppendLine($"Showing {shown:N0} of {total:N0} matching {entity}.");
        text.Length -= Environment.NewLine.Length;
        return text;
    }

    private static bool TryGetDatabaseTarget(JsonElement plan, string field, out int target)
    {
        target = 0;
        if (plan.ValueKind != JsonValueKind.Object || !plan.TryGetProperty("where", out var where) ||
            where.ValueKind != JsonValueKind.Array || where.GetArrayLength() != 1) return false;
        var filter = where[0];
        return HasJsonString(filter, "field", field) &&
            (!filter.TryGetProperty("op", out _) || HasJsonString(filter, "op", "=")) &&
            filter.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out target);
    }

    private static string? FormatDatabaseFact(JsonElement row, string entity, JsonElement plan)
    {
        var fields = row.EnumerateObject().Where(field => field.Name is not ("id" or "sector")).ToArray();
        if (entity == "header" && fields.Length == 1)
        {
            var field = fields[0];
            string landmark = field.Name switch { "stardock" => "StarDock", "rylos" => "Rylos", "alpha_centauri" => "Alpha Centauri", _ => "" };
            if (landmark.Length > 0)
                return field.Value.TryGetInt32(out int location) && location > 0
                    ? $"{landmark} is in sector {location}." : $"The location of {landmark} is missing from the saved database.";
            if (field.Name == "sectors")
                return $"There are {FormatDatabaseValue(field.Value)} sectors in this universe.";
        }
        if (!row.TryGetProperty("sector", out var sector)) return null;
        if (entity == "ports" && !row.TryGetProperty("entity", out _) &&
            row.TryGetProperty("name", out var name) && row.TryGetProperty("type", out var type))
            return $"Sector {sector} has a {type} port named {name}.";
        if (entity is "ships" or "traders" && !row.TryGetProperty("entity", out _) &&
            row.TryGetProperty("name", out name) && row.TryGetProperty("type", out type))
            return entity == "ships" && row.TryGetProperty("owner", out var owner)
                ? $"{name}, a {type} owned by {owner}, is recorded in sector {sector}."
                : $"{name} is recorded in sector {sector} in a {type}.";
        if (entity == "planets" && row.TryGetProperty("id", out var id))
        {
            string planet = $"Planet #{id}";
            if (row.TryGetProperty("name", out name) && !string.IsNullOrWhiteSpace(name.GetString()))
                planet += $" ({name})";
            fields = fields.Where(field => field.Name != "name").ToArray();
            if (fields.Length == 0)
                return sector.TryGetInt32(out int planetSector) && planetSector > 0
                    ? $"{planet} is in sector {planetSector}." : $"{planet} has no recorded sector.";
            if (fields.Length != 1) return null;
            string value = FormatDatabaseValue(fields[0].Value);
            string label = DatabaseFieldLabel(fields[0].Name);
            if (value == "not recorded")
                return $"The saved database has no recorded value for {label} on planet #{id}.";
            return fields[0].Name switch
            {
                "treasury" => $"{planet} has {value} credits in its citadel treasury.",
                "level" => $"{planet} has a level {value} citadel.",
                "shielded" => $"{planet} is {(value == "yes" ? "shielded" : "unshielded")}.",
                "fuel" or "org" or "equ" => $"{planet} has {value} units of {label}.",
                "fighters" or "equ_colonists" or "org_colonists" or "fuel_colonists" => $"{planet} has {value} {label}.",
                _ => null,
            };
        }
        if (fields.Length != 1) return null;
        var measurement = fields[0];
        string formatted = FormatDatabaseValue(measurement.Value);
        return measurement.Name switch
        {
            "warps" => $"Outgoing warps from sector {sector}: {FormatSectorList(measurement.Value)}.",
            "warps_in" => $"Incoming warps to sector {sector}: {FormatSectorList(measurement.Value)}.",
            "fighters.qty" or "fighter_qty" or "armids.qty" or "limpets.qty" when formatted != "not recorded" =>
                $"Sector {sector} has {formatted} {DatabaseFieldLabel(measurement.Name)}.",
            "planet_count" => $"Sector {sector} has {formatted} recorded {(formatted == "1" ? "planet" : "planets")}.",
            "density" => $"The recorded density in sector {sector} is {formatted}.",
            "navhaz" when formatted != "not recorded" => $"The recorded navigation hazard in sector {sector} is {formatted}%.",
            "amount.equ" or "amount.org" or "amount.fuel" when formatted != "not recorded" =>
                $"The port in sector {sector} has a recorded quantity of {formatted} units of {DatabaseFieldLabel(measurement.Name)}.",
            "buy.fuel" or "buy.org" or "buy.equ" => FormatPortMarket(sector, measurement, plan),
            _ => null,
        };
    }

    private static string FormatSectorList(JsonElement value)
        => value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0
            ? string.Join(", ", value.EnumerateArray()) : "none recorded";

    private static string FormatPortMarket(JsonElement sector, JsonProperty measurement, JsonElement plan)
    {
        string product = DatabaseFieldLabel(measurement.Name["buy.".Length..]);
        if (measurement.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return $"The saved database has no trading direction for {product} at the port in sector {sector}.";
        bool buys = measurement.Value.GetBoolean();
        string response = plan.ValueKind != JsonValueKind.Object || !plan.TryGetProperty("market_action", out _) ? ""
            : buys == HasJsonString(plan, "market_action", "buy") ? "Yes. " : "No. ";
        return $"{response}The port in sector {sector} {(buys ? "buys" : "sells")} {product}.";
    }

    private static string DatabaseFieldLabel(string name) => name switch
    {
        "equ" or "amount.equ" or "port.amount.equ" => "equipment",
        "org" or "amount.org" or "port.amount.org" => "organics",
        "fuel" or "amount.fuel" or "port.amount.fuel" => "fuel ore",
        "fighters.qty" or "fighter_qty" => "fighters",
        "armids.qty" => "armid mines",
        "limpets.qty" => "limpet mines",
        "navhaz" => "navigation hazard",
        "equ_colonists" => "equipment colonists",
        "org_colonists" => "organics colonists",
        "fuel_colonists" => "fuel ore colonists",
        "warps" => "outgoing warps",
        "warps_in" => "incoming warps",
        "level" => "citadel level",
        "stardock" => "StarDock sector",
        "rylos" => "Rylos sector",
        "alpha_centauri" => "Alpha Centauri sector",
        _ => name.Replace('_', ' '),
    };

    private static string FormatDatabaseValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => "yes",
        JsonValueKind.False => "no",
        JsonValueKind.Null => "not recorded",
        JsonValueKind.Number when value.TryGetInt64(out long number) => number == -1 ? "not recorded" : $"{number:N0}",
        JsonValueKind.Array when value.GetArrayLength() == 0 => "none recorded",
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(FormatDatabaseValue)),
        JsonValueKind.Object => string.Join(", ", value.EnumerateObject().Select(field =>
            $"{DatabaseFieldLabel(field.Name)} {FormatDatabaseValue(field.Value)}")),
        JsonValueKind.String when string.IsNullOrWhiteSpace(value.GetString()) => "not recorded",
        _ => value.ToString(),
    };

    private static StringBuilder FormatPlanetSectors(JsonElement answer)
    {
        int minimum = answer.GetProperty("minimum").GetInt32();
        int total = answer.GetProperty("total_count").GetInt32();
        string planets = minimum == 1 ? "planet" : "planets";
        string scope = answer.GetProperty("ownership").GetString() switch
        {
            "mine" => "of your personal or corporate planets",
            "personal" => "of your personal planets",
            "corp" => "of your corporation's planets",
            _ => planets,
        };
        string requirement = $"at least {minimum:N0} {scope}";
        string sector = answer.TryGetProperty("figged_only", out var figged) && figged.ValueKind == JsonValueKind.True
            ? "figged sector" : "sector";
        string summary = total switch
        {
            0 => $"The saved database shows no {sector}s with {requirement}.",
            1 => $"The saved database shows 1 {sector} with {requirement}.",
            _ => $"The saved database shows {total:N0} {sector}s with {requirement}.",
        };
        var text = new StringBuilder(summary);
        var rows = answer.GetProperty("result");
        if (rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rows.EnumerateArray().Take(30))
            {
                int count = row.GetProperty("planet_count").GetInt32();
                text.Append($"\nSector {row.GetProperty("sector").GetInt32()} has {count:N0} matching {(count == 1 ? "planet" : "planets")}.");
            }
            int shown = Math.Min(rows.GetArrayLength(), 30);
            if (shown < total)
                text.Append($"\nShowing {shown:N0} of {total:N0} matching sectors.");
        }
        if (answer.TryGetProperty("ownership_context_incomplete", out var incomplete) && incomplete.ValueKind == JsonValueKind.True)
            text.Append("\nNamed claims can be counted when MTC knows your current trader and corporation.");
        return text;
    }

    private static void AppendDatabaseSavedFile(StringBuilder text, JsonElement payload)
    {
        if (payload.TryGetProperty("saved_file", out var saved))
            text.Append("\nSaved ").Append(saved.GetProperty("count")).Append(" sectors to ").Append(saved.GetProperty("path").GetString());
    }

    private static string FormatDatabaseCount(JsonElement plan, string entity, long count)
    {
        if (entity == "sectors" && !plan.TryGetProperty("source_list", out _) && !plan.TryGetProperty("neighbor", out _) &&
            plan.TryGetProperty("where", out var where) && where.ValueKind == JsonValueKind.Array && where.GetArrayLength() == 1)
        {
            var filter = where[0];
            if (filter.ValueKind == JsonValueKind.Object && HasJsonString(filter, "field", "planet_count") &&
                HasJsonString(filter, "op", ">") && filter.TryGetProperty("value", out var minimum) &&
                minimum.ValueKind == JsonValueKind.Number && minimum.TryGetInt64(out long value) && value == 0)
            {
                return count switch
                {
                    0 => "You have no sectors with planets in them.",
                    1 => "You have 1 sector with planets in it.",
                    _ => $"You have {count:N0} sectors with planets in them.",
                };
            }
        }

        plan.TryGetProperty("where", out var conditions);
        if (entity == "sectors" &&
            conditions.ValueKind == JsonValueKind.Array && conditions.GetArrayLength() == 1 &&
            conditions[0].ValueKind == JsonValueKind.Object && HasJsonString(conditions[0], "field", "figsec") &&
            HasJsonString(conditions[0], "op", "truthy"))
            return $"You have {count:N0} recorded figged {(count == 1 ? "sector" : "sectors")}.";
        string label = entity switch
        {
            "header" => count == 1 ? "header record" : "header records",
            "vars" => count == 1 ? "variable" : "variables",
            _ when count == 1 && entity.EndsWith('s') => entity[..^1],
            _ => entity,
        };
        if (TryGetDatabaseTarget(plan, "sector", out int sector))
            return $"Sector {sector} has {count:N0} recorded {label}.";
        if (entity == "sectors" && conditions.ValueKind == JsonValueKind.Array && conditions.GetArrayLength() == 1 &&
            HasJsonString(conditions[0], "field", "explored") && HasJsonString(conditions[0], "op", ">"))
            return $"The saved database shows {count:N0} explored {label}.";
        if (plan.TryGetProperty("where", out var filters) && filters.ValueKind == JsonValueKind.Array &&
            filters.GetArrayLength() == 0)
            return $"The saved database has {count:N0} recorded {label}.";
        return $"Found {count:N0} matching {label}.";
    }

    private static bool HasJsonString(JsonElement obj, string name, string expected)
        => obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.ValueEquals(expected);

    private static string ReadDatabaseError(JsonElement result)
    {
        if (result.TryGetProperty("structuredContent", out var payload) && ReadErrorMessage(payload) is { } structured)
            return structured;
        if (result.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in content.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || !type.ValueEquals("text") ||
                    !item.TryGetProperty("text", out var value) || value.ValueKind != JsonValueKind.String ||
                    value.GetString() is not { Length: > 0 } message || string.IsNullOrWhiteSpace(message))
                    continue;
                try
                {
                    using var document = JsonDocument.Parse(message);
                    if (ReadErrorMessage(document.RootElement) is { } detail)
                        return detail;
                }
                catch (JsonException) { return message; }
            }
        }
        return "TWXDB query failed.";
    }

    private static string? ReadErrorMessage(JsonElement payload)
        => payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("error", out var error) &&
           error.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(error.GetString())
            ? error.GetString() : null;
}
