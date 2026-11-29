using System.Net;
using System.Text.Json;
using MTC;

internal static class AssistantLogToolTests
{
    internal static async Task RunAsync()
    {
        var directory = Directory.CreateTempSubdirectory("mtc-log-tool-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "2026-11-25 fixture.log"),
                "R doom - Net 100 credits in 12 turns.\nR someone - Net 999 credits.\n");
            File.WriteAllText(Path.Combine(directory.FullName, "2026-11-26 fixture.log"),
                "R doom - SDT starting up\nR doom - Net 200 credits in 22 turns.\n");
            File.WriteAllText(Path.Combine(directory.FullName, "2026-11-26 other_game.log"),
                "R doom - Net 999 credits.\n");
            File.WriteAllText(Path.Combine(directory.FullName, "2026-11-27 fixture.log"),
                "R doom - Net 999 credits.\n");
            const string sales = """
                '[Merch] {sb} - Planet Merchant starting up!
                Command [TL=00:00:00]:[522] (?=Help)? : P
                Negotiate agreement with which planet <Q to abort> ? 20
                You have 190,122,739 credits.
                How many units of Organics do you want to sell [65530]? 0
                You have 190,122,739 credits.
                How many units of Equipment do you want to sell [57202]? 57202
                Agreed, 57,202 units.
                You drive a hard bargain, but we'll take them.
                You have 198,827,902 credits.
                How many units of Fuel Ore do you want to sell [100]? 100
                Agreed, 100 units.
                You have 198,828,002 credits.
                How many units of Organics do you want to sell [100]? 100
                Agreed, 100 units.
                Our final offer is 1 credits.
                You have 198,828,002 credits.
                '[Merch] {sb} - Planet Merchant completed.
                """;
            File.AppendAllText(Path.Combine(directory.FullName, "2026-11-26 fixture.log"), sales);
            File.AppendAllText(Path.Combine(directory.FullName, "2026-11-26 fixture.log"),
                "\n" + string.Concat(Enumerable.Range(1, 55).Select(i => $"Probe value=[{i}].\n")));
            var day = new DateOnly(2026, 11, 26);
            var query = new GameAgentLogQuery(["Probe value="], day, day);
            string firstPage = GameAgentWorkspace.QueryGameLogs(directory.FullName, "fixture", query, CancellationToken.None);
            string secondPage = GameAgentWorkspace.QueryGameLogs(directory.FullName, "fixture",
                query with { Offset = 40 }, CancellationToken.None);
            string sum = GameAgentWorkspace.QueryGameLogs(directory.FullName, "fixture",
                query with { Operation = GameAgentLogOperation.Sum, Before = "value=[", After = "]" }, CancellationToken.None);
            string count = GameAgentWorkspace.QueryGameLogs(directory.FullName, "fixture",
                query with { Operation = GameAgentLogOperation.Count }, CancellationToken.None);
            if (!firstPage.Contains("Next offset: 40.") || !secondPage.Contains("Probe value=[55]") ||
                !secondPage.Contains("Returned 15 lines") || !count.Contains("Matching lines: 55.") ||
                !sum.Contains("Sum of extracted values: 1540."))
                throw new Exception("Full-log counts, sums, and search pagination did not include records beyond the first page.");
            foreach (var (question, expected) in new[]
            {
                ("how many ports have I sold product to yesterday?", "1 distinct port"),
                ("how many successful sales did merchant have yesterday?", "2 successful commodity sales"),
            })
            {
                if (GameAgentWorkspace.Route(question).Kind != GameAgentRequestKind.History ||
                    GameAgentSales.TryAnswer(question, directory.FullName, "fixture",
                        new DateOnly(2026, 11, 27), CancellationToken.None)?.Contains(expected) != true)
                    throw new Exception($"The history query did not count confirmed sale receipts: {question}");
            }

            foreach (bool openAi in new[] { true, false })
            {
                int searches = 0;
                var request = new GameAgentModelRequest
                {
                    Prompt = "how much cash has doom made in this tsdt run so far?",
                    Context = new GameAgentContextSnapshot { GameName = "fixture" },
                    QueryGameLog = (query, token) =>
                    {
                        searches++;
                        return Task.FromResult(GameAgentWorkspace.QueryGameLogs(directory.FullName, "fixture", query, token));
                    },
                };
                using var handler = new FixtureProvider(openAi);
                using var http = new HttpClient(handler);
                using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var endpoint = new Uri(openAi ? "http://fixture/v1/responses" : "http://fixture/api/chat");
                string answer = openAi
                    ? await GameAgentLogTool.AskOpenAiAsync(http, endpoint, "fixture", "test-key", request, cancellation.Token)
                    : await GameAgentLogTool.AskOllamaAsync(http, endpoint, "fixture", request, cancellation.Token);
                if (answer != "Doom reported 300 credits." || searches != 1 || handler.Requests != 2)
                    throw new Exception("The log lookup did not complete a provider round trip.");
            }
            Console.WriteLine("PASS: Ollama and OpenAI tool calls return bounded evidence across dated logs for the selected game");
            await CheckOpenRouterAsync(directory.FullName);
            await CheckOpenRouterLookupsAsync(directory.FullName, "fixture", "How often did Doom report profit?",
                "search_game_log",
                [
                    """{"terms":["doom","Net"],"from":"2026-11-25","through":"2026-11-26"}""",
                    """{"through":"2026-11-26","from":"2026-11-25","terms":["doom","Net"]}""",
                ],
                "Net 100", expectedLookups: 1);
            await CheckOpenRouterLookupsAsync(directory.FullName, "fixture", "Read the matching Doom reports.",
                "search_game_log",
                [.. Enumerable.Range(0, 4).Select(offset =>
                    JsonSerializer.Serialize(new { terms = new[] { "doom", "Net" }, from = "2026-11-25", through = "2026-11-26", offset }))],
                "Net 100", expectedLookups: 4, declineFinalAnswer: true);
            Console.WriteLine("PASS: repeated OpenRouter lookups are reused, and exhausting the budget still returns available evidence");
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task CheckOpenRouterLookupsAsync(string logDirectory, string game, string question,
        string tool, string[] arguments, string evidence, int expectedLookups, bool declineFinalAnswer = false)
    {
        using var handler = new OpenRouterLoopFixture(question, tool, arguments, evidence, declineFinalAnswer);
        using var http = new HttpClient(handler);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        int lookups = 0;
        string result = await GameAgentLogTool.AskOpenRouterAsync(http, new Uri("https://openrouter.ai/api/v1/chat/completions"),
            "x-ai/grok-4.7", "fixture-router-key", new GameAgentModelRequest
            {
                Prompt = question,
                Context = new GameAgentContextSnapshot { GameName = game },
                QueryGameLog = (query, token) =>
                {
                    lookups++;
                    return Task.FromResult(GameAgentWorkspace.QueryGameLogs(logDirectory, game, query, token));
                },
            }, timeout.Token);
        if (lookups != expectedLookups || handler.ToolRequests != arguments.Length || handler.FinalRequests != 1 ||
            (declineFinalAnswer ? !result.Contains(evidence) || !result.Contains("MTC collected") :
                result != $"Verified: {evidence}"))
            throw new Exception("OpenRouter repeated lookups or lost the evidence during finalization.");
    }

    private sealed class OpenRouterLoopFixture(string question, string tool, string[] arguments, string evidence,
        bool declineFinalAnswer) : HttpMessageHandler
    {
        internal int ToolRequests { get; private set; }
        internal int FinalRequests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            JsonElement root = document.RootElement;
            JsonElement messages = root.GetProperty("messages");
            if (root.TryGetProperty("tools", out _))
            {
                int next = ToolRequests++;
                if (next >= arguments.Length || root.GetProperty("tool_choice").GetString() != "auto")
                    throw new Exception("OpenRouter kept supplying tools instead of finalizing the answer.");
                if (next > 0 && messages.EnumerateArray().Last().GetProperty("tool_call_id").GetString() != $"lookup-{next - 1}")
                    throw new Exception("The tool result was not correlated to its call.");
                return Render(new
                {
                    choices = new[] { new { message = new
                    {
                        role = "assistant",
                        tool_calls = new[] { new { id = $"lookup-{next}", type = "function",
                            function = new { name = tool, arguments = arguments[next] } } },
                    } } },
                });
            }
            FinalRequests++;
            string? prompt = messages[1].GetProperty("content").GetString();
            if (root.TryGetProperty("tool_choice", out _) || messages.GetArrayLength() != 2 || prompt == null ||
                !prompt.Contains(question) || !prompt.Contains(evidence))
                throw new Exception("The plain completion did not retain the question and local evidence.");
            return Render(new { choices = new[] { new
            {
                message = new { role = "assistant", content = declineFinalAnswer ? null : $"Verified: {evidence}" },
            } } });
        }

        private static HttpResponseMessage Render(object payload) =>
            new(HttpStatusCode.OK) { Content = System.Net.Http.Json.JsonContent.Create(payload) };
    }

    private static async Task CheckOpenRouterAsync(string directory)
    {
        using var handler = new OpenRouterFixture();
        using var http = new HttpClient(handler);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var config = new GameAgentProviderConfig { Provider = "openrouter", Model = "vendor/model", ApiKey = "fixture-router-key" };
        var fallback = new LocalObserverGameAgentModel();
        var models = await GameAgentProviders.GetAvailableModelsAsync(config, timeout.Token, http);
        if (!models.SequenceEqual(new[] { "vendor/model", "vendor/second" }))
            throw new Exception("OpenRouter model IDs were not read from the catalog.");
        var model = GameAgentProviders.BuildModel(config, fallback, http);
        var context = new GameAgentContextSnapshot { GameName = "fixture" };
        var simple = await model.AskAsync(new() { Prompt = "Say ready.", Context = context }, timeout.Token);
        int queries = 0;
        var evidence = await model.AskAsync(new()
        {
            Prompt = "How much cash has doom made?",
            Context = context,
            QueryGameLog = (query, token) =>
            {
                queries++;
                return Task.FromResult(GameAgentWorkspace.QueryGameLogs(directory, context.GameName, query, token));
            },
        }, timeout.Token);
        var noKey = GameAgentProviders.BuildModel(new() { Provider = "openrouter", Model = "vendor/model" }, fallback, http);
        var unavailable = await noKey.AskAsync(new() { Prompt = "Say ready.", Context = context }, timeout.Token);
        if (!simple.UsedExternalModel || simple.Content != "Ready." ||
            !evidence.UsedExternalModel || evidence.Content != "Doom reported 300 credits." ||
            queries != 1 || handler.Requests != 4 || unavailable.UsedExternalModel ||
            !unavailable.Content.Contains("OpenRouter API key is not configured."))
            throw new Exception("OpenRouter chat, tool follow-up, or missing-key fallback failed.");
        Console.WriteLine("PASS: OpenRouter catalog, authenticated chat, and game-scoped tool round trip");
    }

    private sealed class OpenRouterFixture : HttpMessageHandler
    {
        internal int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            if (request.RequestUri?.Host != "openrouter.ai" ||
                request.Headers.Authorization is not { Scheme: "Bearer", Parameter: "fixture-router-key" })
                throw new Exception("OpenRouter did not use its configured host and credentials.");
            if (request.Method == HttpMethod.Get)
            {
                if (request.RequestUri.PathAndQuery != "/api/v1/models?supported_parameters=tools")
                    throw new Exception("The model picker did not request the tool-capable catalog.");
                return Reply("""{"data":[{"id":"vendor/second"},{"id":"vendor/model"},{"id":"vendor/model"}]}""");
            }
            if (request.RequestUri.AbsolutePath != "/api/v1/chat/completions" || request.Method != HttpMethod.Post)
                throw new Exception("OpenRouter chat used the wrong API.");
            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            JsonElement body = document.RootElement;
            if (body.GetProperty("model").GetString() != "vendor/model" ||
                !body.TryGetProperty("max_completion_tokens", out _) || body.TryGetProperty("max_tokens", out _) ||
                body.GetProperty("stream").GetBoolean())
                throw new Exception("OpenRouter used an unexpected chat payload.");
            if (Requests == 2)
                return Reply("""{"choices":[{"message":{"role":"assistant","content":"Ready."}}]}""");
            if (!body.GetProperty("provider").GetProperty("require_parameters").GetBoolean() ||
                body.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString() != "search_game_log")
                throw new Exception("OpenRouter was not asked to route to a tool-capable backend.");
            if (Requests == 3)
                return Reply("""
                    {"choices":[{"message":{"role":"assistant","content":null,"reasoning_details":[{"id":"keep-me"}],"tool_calls":[{"id":"log-call","type":"function","function":{"name":"search_game_log","arguments":"{\"terms\":[\"doom\",\"Net\"],\"from\":\"2026-11-25\",\"through\":\"2026-11-26\"}"}}]}}]}
                    """);
            var messages = body.GetProperty("messages");
            if (messages[2].GetProperty("reasoning_details")[0].GetProperty("id").GetString() != "keep-me" ||
                messages[3].GetProperty("tool_call_id").GetString() != "log-call" ||
                messages[3].GetProperty("role").GetString() != "tool")
                throw new Exception("OpenRouter tool results did not preserve the call ID and reasoning metadata.");
            string evidence = messages[3].GetProperty("content").GetString()!;
            if (!evidence.Contains("Net 100") || !evidence.Contains("Net 200") || evidence.Contains("999"))
                throw new Exception("OpenRouter log evidence was not scoped to the selected game and date range.");
            return Reply("""{"choices":[{"message":{"role":"assistant","content":"Doom reported 300 credits."}}]}""");
        }

        private static HttpResponseMessage Reply(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json) };
    }

    private sealed class FixtureProvider(bool openAi) : HttpMessageHandler
    {
        internal int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            JsonElement root = body.RootElement;
            Requests++;
            if (Requests == 1)
            {
                if (!root.GetProperty("tools")[0].GetRawText().Contains("search_game_log", StringComparison.Ordinal))
                    throw new Exception("The provider did not receive the local log tool.");
                if (!root.GetProperty("tools")[1].GetRawText().Contains("aggregate_game_log", StringComparison.Ordinal))
                    throw new Exception("The provider did not receive the full-log aggregation tool.");
                if (!root.GetRawText().Contains("TradeWars transaction evidence", StringComparison.Ordinal))
                    throw new Exception("The provider did not receive the TradeWars reference material.");
                if (openAi && (root.GetProperty("store").GetBoolean() || request.Headers.Authorization?.Parameter != "test-key"))
                    throw new Exception("OpenAI log tools should use authenticated stateless requests.");
                return Reply(openAi
                    ? """{"output":[{"type":"function_call","name":"search_game_log","call_id":"call_123","arguments":"{\"terms\":[\"doom\",\"Net\"],\"from\":\"2026-11-25\",\"through\":\"2026-11-26\"}"}]}"""
                    : """{"message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"search_game_log","arguments":{"terms":["doom","Net"],"from":"2026-11-25","through":"2026-11-26"}}}]}}""");
            }

            JsonElement result = root.GetProperty(openAi ? "input" : "messages").EnumerateArray().Last();
            if (openAi && result.GetProperty("call_id").GetString() != "call_123")
                throw new Exception("Responses tool output was not correlated with the requested call.");
            if (!openAi && result.GetProperty("tool_name").GetString() != "search_game_log")
                throw new Exception("Ollama tool output was not correlated with the requested call.");
            string evidence = result.GetProperty(openAi ? "output" : "content").GetString()!;
            if (!evidence.Contains("[2026-11-25 fixture.log] R doom - Net 100") ||
                !evidence.Contains("[2026-11-26 fixture.log] R doom - Net 200") ||
                evidence.Contains("999") || evidence.Contains("other_game"))
                throw new Exception("Log evidence did not preserve game, terms, and date bounds.");
            return Reply(openAi
                ? """{"output":[{"type":"message","content":[{"type":"output_text","text":"Doom reported 300 credits."}]}]}"""
                : """{"message":{"role":"assistant","content":"Doom reported 300 credits."}}""");
        }

        private static HttpResponseMessage Reply(string json)
            => new(HttpStatusCode.OK) { Content = new StringContent(json) };
    }

    internal static async Task CheckNovemberVisitsAsync(string logDirectory, int? databasePort = null)
    {
        const string question = "how many sectors did I visit yesterday?";
        if (GameAgentWorkspace.Route(question).Kind != GameAgentRequestKind.History)
            throw new Exception("The exact question must route to game history.");
        foreach (bool openAi in new[] { true, false })
        {
            var conversation = new GameAgentConversation();
            var request = new GameAgentModelRequest
            {
                Prompt = question,
                Context = new GameAgentContextSnapshot { GameName = "noverdu_d" },
                QueryGameLog = (query, token) =>
                    Task.FromResult(GameAgentWorkspace.QueryGameLogs(logDirectory, "noverdu_d", query, token,
                        conversation.SaveValues)),
            };
            using var http = new HttpClient(new VisitsProvider(openAi, question));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var endpoint = new Uri("http://fixture");
            string answer = openAi
                ? await GameAgentLogTool.AskOpenAiAsync(http, endpoint, "fixture", "", request, timeout.Token)
                : await GameAgentLogTool.AskOllamaAsync(http, endpoint, "fixture", request, timeout.Token);
            if (answer != "162 distinct sectors.")
                throw new Exception("The model fixture did not receive the full-log count.");
            if (databasePort is not int port) continue;
            string followUp = "how many of those sectors had ports?";
            if (GameAgentWorkspace.Route(followUp).Kind != GameAgentRequestKind.FollowUp)
                throw new Exception("A contextual follow-up was sent to the unscoped database route.");
            conversation.AddTurn("You", question);
            conversation.AddTurn("Assistant", answer);
            var followUpRequest = new GameAgentModelRequest
            {
                Prompt = followUp, Context = request.Context, ConversationContext = conversation.Describe(),
                QueryGameLog = request.QueryGameLog,
                CountSavedRecords = (entity, field, id, token) => conversation.FindValues(id) is { } values
                    ? TwxdbAssistantService.CountSavedRecordsAsync("noverdu_d", entity, field, values, port, token)
                    : throw new Exception("The earlier tool data was lost."),
            };
            using var followUpHttp = new HttpClient(new FollowUpProvider(openAi, question, followUp));
            string followUpAnswer = openAi
                ? await GameAgentLogTool.AskOpenAiAsync(followUpHttp, endpoint, "fixture", "", followUpRequest, timeout.Token)
                : await GameAgentLogTool.AskOllamaAsync(followUpHttp, endpoint, "fixture", followUpRequest, timeout.Token);
            if (followUpAnswer != "162 of those sectors have saved port records.")
                throw new Exception("The provider did not see the scoped database count.");
        }
        await CheckOpenRouterLookupsAsync(logDirectory, "noverdu_d", question, "aggregate_game_log",
            [
                """{"terms":["Command [TL=","(?=Help)?"],"from":"2026-11-26","through":"2026-11-26","operation":"distinct","before":"]:[","after":"]"}""",
                """{"operation":"distinct","after":"]","before":"]:[","through":"2026-11-26","from":"2026-11-26","terms":["Command [TL=","(?=Help)?"]}""",
            ],
            "Distinct extracted values: 162.", expectedLookups: 1);
        Console.WriteLine("PASS: simulated repeating OpenRouter tool calls finalize from the actual noverdu_d log count");
        Console.WriteLine($"PASS: {question} — 162 distinct sectors in the full 2026-11-26 noverdu_d log");
        if (databasePort.HasValue)
            Console.WriteLine("PASS: exact follow-up received prior turns and checked only the 162 retained IDs against the live saved XDB");
    }

    private sealed class FollowUpProvider(bool openAi, string original, string followUp) : HttpMessageHandler
    {
        private int _requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string body = await request.Content!.ReadAsStringAsync(token);
            if (++_requests == 1)
            {
                if (!body.Contains(original) || !body.Contains(followUp) || !body.Contains("result-1: 162 values."))
                    throw new Exception("The response request was missing recent turns or reusable data.");
                return Render(openAi
                    ? """{"output":[{"type":"function_call","name":"count_saved_records_in_result","call_id":"ports","arguments":"{\"result_id\":\"result-1\",\"entity\":\"ports\",\"match_field\":\"sector\"}"}]}"""
                    : """{"message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"count_saved_records_in_result","arguments":{"result_id":"result-1","entity":"ports","match_field":"sector"}}}]}}""");
            }
            if (!body.Contains("162") || body.Contains("15,202") || !body.Contains("matching ports"))
                throw new Exception("Expected a scoped count from the saved database.");
            return Render(openAi
                ? """{"output":[{"type":"message","content":[{"type":"output_text","text":"162 of those sectors have saved port records."}]}]}"""
                : """{"message":{"role":"assistant","content":"162 of those sectors have saved port records."}}""");
        }

        private static HttpResponseMessage Render(string json)
            => new(HttpStatusCode.OK) { Content = new StringContent(json) };
    }

    private sealed class VisitsProvider(bool openAi, string question) : HttpMessageHandler
    {
        private int _requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string body = await request.Content!.ReadAsStringAsync(token);
            if (++_requests == 1)
            {
                if (!body.Contains(question) || !body.Contains("aggregate_game_log"))
                    throw new Exception("The visit question was not supplied with the full-log tool.");
                return Render(openAi
                    ? """{"output":[{"type":"function_call","name":"aggregate_game_log","call_id":"visits","arguments":"{\"terms\":[\"Command [TL=\",\"(?=Help)?\"],\"from\":\"2026-11-26\",\"through\":\"2026-11-26\",\"operation\":\"distinct\",\"before\":\"]:[\",\"after\":\"]\"}"}]}"""
                    : """{"message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"aggregate_game_log","arguments":{"terms":["Command [TL=","(?=Help)?"],"from":"2026-11-26","through":"2026-11-26","operation":"distinct","before":"]:[","after":"]"}}}]}}""");
            }
            if (!body.Contains("Distinct extracted values: 162.") ||
                !body.Contains("Scanned complete files: 2026-11-26 noverdu_d.log."))
                throw new Exception("Expected 162 distinct sectors from the complete dated log.");
            return Render(openAi
                ? """{"output":[{"type":"message","content":[{"type":"output_text","text":"162 distinct sectors."}]}]}"""
                : """{"message":{"role":"assistant","content":"162 distinct sectors."}}""");
        }

        private static HttpResponseMessage Render(string json)
            => new(HttpStatusCode.OK) { Content = new StringContent(json) };
    }
}
