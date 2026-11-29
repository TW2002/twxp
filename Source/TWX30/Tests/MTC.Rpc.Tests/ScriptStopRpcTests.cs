using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MTC;
using TWXProxy.Core;

internal static class ScriptStopRpcTests
{
    public static async Task RunAsync(MtcJsonRpcServer server, string token)
    {
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var endpoint = new UriBuilder(server.Endpoint) { Scheme = "ws" };
        await socket.ConnectAsync(endpoint.Uri, timeout.Token);
        await socket.SendAsync(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":3,"method":"mtc.subscribe"}""").AsMemory(),
            WebSocketMessageType.Text, true, timeout.Token);
        using (var reply = await ReadAsync())
            Check(reply.RootElement.GetProperty("result").GetProperty("subscribed").GetBoolean(), "Subscription failed");

        string cwd = Directory.GetCurrentDirectory();
        string root = Directory.CreateTempSubdirectory("rpc-script-stop-").FullName;
        try
        {
            var context = new TwxRuntimeContext("rpc-script-stop");
            using var scope = GlobalModules.UseRuntimeContext(context);
            using var interpreter = new ModInterpreter { RuntimeContext = context, ProgramDir = root, ScriptDirectory = root };
            using var game = new GameInstance("rpc-script-stop", "127.0.0.1", 0, 0, interpreter: interpreter, runtimeContext: context);
            int removals = 0;
            game.ScriptStopped += (_, args) =>
            {
                Check(interpreter.Count == 0, "Stop event fired before removal");
                Check(args is ScriptStoppedEventArgs, "Missing stop identity");
                removals++;
                server.PublishScriptStopped(game.GameName, (ScriptStoppedEventArgs)args);
            };

            string waiting = Path.Combine(root, "waiting.ts");
            File.WriteAllText(waiting, "pause\n");
            interpreter.LoadAtLabel(waiting, silent: true, "", script => script.System = true);
            var handle = interpreter.GetScript(0)!;
            string reference = ProxyGameOperations.GetRunningScripts(interpreter).Single().Reference;
            interpreter.StopByHandle(handle);
            interpreter.StopByHandle(handle);
            using (var message = await ReadAsync())
                Verify(message.RootElement, 1, "waiting.ts", reference, system: true, bot: false);

            string completed = Path.Combine(root, "completed.ts");
            File.WriteAllText(completed, "halt\n");
            string completedReference = "";
            interpreter.LoadAtLabel(completed, silent: true, "", script =>
            {
                script.IsBot = true;
                completedReference = ProxyGameOperations.GetRunningScripts(interpreter).Single().Reference;
            });
            using (var message = await ReadAsync())
                Verify(message.RootElement, 2, "completed.ts", completedReference, system: false, bot: true);
            Check(removals == 2, "Incorrect stop count");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
            Directory.Delete(root, recursive: true);
        }

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", timeout.Token);
        Console.WriteLine("PASS: read-only subscription receives identified manual and natural stops exactly once");

        async Task<JsonDocument> ReadAsync()
        {
            var buffer = new byte[4096];
            using var payload = new MemoryStream();
            ValueWebSocketReceiveResult frame;
            do
            {
                frame = await socket.ReceiveAsync(buffer.AsMemory(), timeout.Token);
                Check(frame.MessageType == WebSocketMessageType.Text, "Expected a text frame");
                payload.Write(buffer, 0, frame.Count);
            } while (!frame.EndOfMessage);

            return JsonDocument.Parse(payload.ToArray());
        }
    }

    private static void Verify(JsonElement notification, long sequence, string name, string reference, bool system, bool bot)
    {
        Check(notification.GetProperty("method").GetString() == "mtc.event", "Unexpected notification method");
        Check(notification.GetProperty("sequence").GetInt64() == sequence, "Incorrect notification sequence");
        var evt = notification.GetProperty("params");
        Check(evt.GetProperty("kind").GetInt32() == 8, "Incorrect script stop event kind");
        Check(evt.GetProperty("gameName").GetString() == "rpc-script-stop", "Wrong game identity");
        var meta = evt.GetProperty("metadata");
        Check(meta.GetProperty("eventType").GetString() == "scriptStopped", "Missing event type");
        Check(meta.GetProperty("name").GetString() == name, "Wrong stopped script name");
        Check(meta.GetProperty("reference").GetString() == reference, "Wrong stopped script path");
        Check(meta.GetProperty("isSystemScript").GetString() == (system ? "true" : "false"), "Incorrect system flag");
        Check(meta.GetProperty("isBot").GetString() == (bot ? "true" : "false"), "Incorrect bot flag");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
