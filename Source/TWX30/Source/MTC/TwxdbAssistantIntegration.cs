using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MTC;

public partial class MainWindow
{
    private async Task OnToolsStartTwxdbAssistantAsync()
    {
        try
        {
            _appPrefs.ReloadGameAgentPreferences();
            int port = _appPrefs.GameAgentTwxdbPort;
            await TwxdbAssistantService.EnsureRunningAsync(port, CancellationToken.None);
            await ShowMessageAsync("TWXDB Assistant",
                $"The MCP server is running.\n\n{TwxdbAssistantService.Endpoint(port, "mcp")}");
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("TWXDB Assistant", $"Could not start the MCP server.\n\n{ex.Message}");
        }
    }
}

internal static class TwxdbAssistantService
{
    internal const int DefaultPort = 8765;
    private static readonly SemaphoreSlim TwxdbAssistantStartup = new(1);
    private static readonly HttpClient TwxdbAssistantClient = new() { Timeout = TimeSpan.FromSeconds(90) };

    internal static string Endpoint(int port, string path)
        => $"http://127.0.0.1:{AppPreferences.NormalizeGameAgentPort(port, DefaultPort)}/{path}";

    internal static async Task SaveSharedSettingsAsync(AppPreferences preferences, AppPreferences draft)
    {
        preferences.ReloadGameAgentPreferences();
        if (preferences.GameAgentTwxdbPort == draft.GameAgentTwxdbPort)
        {
            preferences.SaveGameAgentPreferences(draft);
            return;
        }

        using var startupLock = await LockHelperStartupAsync(preferences.GameAgentTwxdbPort, CancellationToken.None);
        if (await IsTwxdbAssistantRunningAsync(preferences.GameAgentTwxdbPort, CancellationToken.None))
            throw new InvalidOperationException("Wait for the shared TWXDB helper to go idle before changing its port.");
        preferences.SaveGameAgentPreferences(draft);
    }

    internal static Task<string> QueryAsync(GameAgentContextSnapshot context, string question, int port, CancellationToken token)
        => QueryAsync(context.GameName, question, token,
            context.Connected ? context.TraderName : "", context.Connected ? Math.Max(0, context.Corp) : 0, port);

    internal static async Task<string> QueryAsync(string game, string question, CancellationToken token,
        string traderName = "", int corp = 0, int port = DefaultPort)
    {
        if (string.IsNullOrWhiteSpace(question) || question.Length > 4000)
            throw new InvalidOperationException("Enter a database question of at most 4,000 characters.");

        const int requestId = 1;
        using var document = await SendQueryAsync(port, BuildQueryRequest(requestId, game, question, traderName, corp),
            token).ConfigureAwait(false);
        return ReadQueryReply(document.RootElement, requestId, game);
    }

    internal static async Task<string> CountSavedRecordsAsync(string game, string entity, string field,
        string[] values, int port, CancellationToken token)
    {
        var keys = values.SelectMany(value =>
        {
            if (long.TryParse(value, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out long id))
                return new object[] { value, id };
            return new object[] { value };
        }).ToArray();
        const int requestId = 1;
        string payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0", id = requestId, method = "tools/call",
            @params = new
            {
                name = "execute_twxdb_plan",
                arguments = new
                {
                    plan = new
                    {
                        v = 1, op = "query", game, entity, aggregate = "count",
                        where = new[] { new { field, op = "in", value = keys } },
                    },
                },
            },
        });
        using var document = await SendQueryAsync(port, payload, token).ConfigureAwait(false);
        return ReadQueryReply(document.RootElement, requestId, game);
    }

    internal static async Task<string?> TryQueryAsync(GameAgentContextSnapshot context, string question, int port,
        CancellationToken token)
    {
        if (question.Length > 4000) return null;
        try
        {
            const int requestId = 1;
            using var document = await SendQueryAsync(port, BuildQueryRequest(requestId, context.GameName, question,
                context.Connected ? context.TraderName : "", context.Connected ? Math.Max(0, context.Corp) : 0,
                recognizedOnly: true), token).ConfigureAwait(false);
            return ReadTryQueryReply(document.RootElement, requestId, context.GameName);
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is OperationCanceledException or HttpRequestException or IOException or InvalidOperationException or JsonException
                or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static async Task<JsonDocument> SendQueryAsync(int port, string payload, CancellationToken token)
    {
        await EnsureRunningAsync(port, token).ConfigureAwait(false);
        try
        {
            return await PostQueryAsync(port, payload, token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.InnerException is System.Net.Sockets.SocketException
            { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused })
        {
            // The idle deadline may fall between the health check and the POST.
            await EnsureRunningAsync(port, token).ConfigureAwait(false);
            return await PostQueryAsync(port, payload, token).ConfigureAwait(false);
        }
    }

    internal static async Task WarmupAsync(int port, CancellationToken token)
    {
        const string payload = """{"jsonrpc":"2.0","id":1,"method":"twxdb/warmup"}""";
        try
        {
            using var response = await SendQueryAsync(port, payload, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is OperationCanceledException or HttpRequestException or IOException or InvalidOperationException or JsonException
                or System.ComponentModel.Win32Exception)
        {
            // Local commands still work when the database helper is unavailable.
        }
    }

    private static async Task<JsonDocument> PostQueryAsync(int port, string payload, CancellationToken token)
    {
        using var request = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await TwxdbAssistantClient.PostAsync(Endpoint(port, "mcp"), request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, cancellationToken: token).ConfigureAwait(false);
    }

    internal static string BuildQueryRequest(int requestId, string game, string question, string traderName, int corp,
        bool recognizedOnly = false)
    {
        var arguments = new { game, question, trader_name = traderName, corp };
        if (recognizedOnly)
            return JsonSerializer.Serialize(new { jsonrpc = "2.0", id = requestId, method = "twxdb/tryQuery", @params = arguments });
        return JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0", id = requestId, method = "tools/call",
            @params = new { name = "query_twxdb", arguments },
        });
    }

    internal static string? ReadTryQueryReply(JsonElement envelope, int requestId, string game)
    {
        if (!envelope.TryGetProperty("result", out var result))
            return null; // Older TWXDB builds do not support speculative queries.
        if (result.TryGetProperty("structuredContent", out var payload) &&
            payload.TryGetProperty("handled", out var handled) && handled.ValueKind == JsonValueKind.False)
            return null;
        return ReadQueryReply(envelope, requestId, game);
    }

    internal static string ReadQueryReply(JsonElement envelope, int requestId, string game)
    {
        if (!envelope.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || id.GetInt32() != requestId ||
            !envelope.TryGetProperty("result", out var result))
            throw new InvalidOperationException("TWXDB Assistant did not return a query result.");
        return GameAgentWorkspace.FormatDatabaseReply(result, game);
    }

    internal static async Task EnsureRunningAsync(int port, CancellationToken token)
    {
        port = AppPreferences.NormalizeGameAgentPort(port, DefaultPort);
        if (await IsTwxdbAssistantRunningAsync(port, token).ConfigureAwait(false))
            return;
        await TwxdbAssistantStartup.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using FileStream startupLock = await LockHelperStartupAsync(port, token).ConfigureAwait(false);
            if (await IsTwxdbAssistantRunningAsync(port, token).ConfigureAwait(false))
                return;
            string directory = Path.Combine(AppPaths.ProgramDir, "bin", "twxdb-assistant");
            ProcessStartInfo? startInfo = BuildTwxdbAssistantStartInfo(directory);
            if (startInfo == null && OperatingSystem.IsLinux())
            {
                directory = "/opt/twx30/bin/twxdb-assistant";
                startInfo = BuildTwxdbAssistantStartInfo(directory);
            }
            if (startInfo == null)
            {
                directory = Path.Combine(AppPaths.ProgramDir, "tools", "twxdb-assistant");
                startInfo = BuildTwxdbAssistantStartInfo(directory);
            }
            if (startInfo == null)
                throw new InvalidOperationException($"TWXDB Assistant is not installed in {directory}.");
            startInfo.WorkingDirectory = directory;
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
            startInfo.ArgumentList.Add("--host");
            startInfo.ArgumentList.Add("127.0.0.1");
            startInfo.ArgumentList.Add("--port");
            startInfo.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            startInfo.Environment["TWX30_PROGRAMDIR"] = AppPaths.ProgramDir;
            using var process = Process.Start(startInfo);

            for (int attempt = 0; attempt < 40; attempt++)
            {
                await Task.Delay(250, token).ConfigureAwait(false);
                if (await IsTwxdbAssistantRunningAsync(port, token).ConfigureAwait(false))
                    return;
                // A second MTC instance can win the port while this process exits.
                if (process?.HasExited == true && attempt >= 3) break;
            }
            throw new InvalidOperationException("TWXDB Assistant did not start. Check twxdb-assistant.log in the TWX logs directory.");
        }
        finally { TwxdbAssistantStartup.Release(); }
    }

    private static async Task<FileStream> LockHelperStartupAsync(int port, CancellationToken token)
    {
        string path = Path.Combine(Path.GetTempPath(), $"mtc-twxdb-{port}.startup.lock");
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 120)
            {
                await Task.Delay(100, token).ConfigureAwait(false);
            }
        }
    }

    private static ProcessStartInfo? BuildTwxdbAssistantStartInfo(string assistantDirectory)
    {
        string appScript = Path.Combine(assistantDirectory, "app", "twxdb-mcp.py");
        if (OperatingSystem.IsWindows())
        {
            string python = Path.Combine(assistantDirectory, "runtime", "python", "pythonw.exe");
            if (!File.Exists(python))
                python = Path.Combine(assistantDirectory, "runtime", "python", "python.exe");
            if (!File.Exists(python) || !File.Exists(appScript))
                return null;
            var info = new ProcessStartInfo(python);
            info.ArgumentList.Add(appScript);
            info.ArgumentList.Add("--http");
            return info;
        }

        string launcher = Path.Combine(assistantDirectory, "twxdb-mcp");
        if (!File.Exists(launcher))
            return null;
        var unixInfo = new ProcessStartInfo(launcher);
        unixInfo.ArgumentList.Add("--http");
        return unixInfo;
    }

    private static async Task<bool> IsTwxdbAssistantRunningAsync(int port, CancellationToken token)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(500);
            using HttpResponseMessage response = await TwxdbAssistantClient.GetAsync(Endpoint(port, "health"), timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return false;
            string body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            using JsonDocument document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("server", out JsonElement server)
                && server.TryGetProperty("name", out JsonElement name)
                && string.Equals(name.GetString(), "twxdb-assistant", StringComparison.Ordinal);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return false;
        }
    }
}
