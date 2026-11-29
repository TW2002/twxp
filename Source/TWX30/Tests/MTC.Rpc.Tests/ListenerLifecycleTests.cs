using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using MTC;

internal static class ListenerLifecycleTests
{
    public static async Task Run(MtcRpcBridge bridge)
    {
        void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        using var portProbe = new TcpListener(IPAddress.Loopback, 0);
        portProbe.Start();
        int port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
        var options = new MtcJsonRpcServerOptions
        {
            Enabled = true, BindAddress = "127.0.0.1", Port = port, AuthToken = "lifecycle-test"
        };
        using var server = new MtcJsonRpcServer(bridge);
        server.ApplyOptions(options);
        Check(server.IsRunning && server.ListeningPort > port,
            "Occupied port did not advance to the next available RPC listener port");
        int fallbackPort = server.ListeningPort;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        async Task Healthy()
        {
            var until = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < until)
            {
                try
                {
                    if (server.IsRunning && (await http.GetAsync(server.Endpoint + "health")).IsSuccessStatusCode)
                        return;
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) { }
                await Task.Delay(50);
            }
            throw new Exception("Enabled RPC listener did not recover automatically");
        }
        await Healthy();
        Check(server.ListeningPort == fallbackPort, "RPC listener changed its fallback port unexpectedly");
        using var otherServer = new MtcJsonRpcServer(new MtcRpcBridge
        {
            GetContextAsync = _ => Task.FromResult(new GameAgentContextSnapshot { GameName = "other-proxy" }),
            GetRecentEventsAsync = bridge.GetRecentEventsAsync,
            QuerySectorAsync = bridge.QuerySectorAsync,
            ListScriptsAsync = bridge.ListScriptsAsync,
            GetDebugSettingsAsync = bridge.GetDebugSettingsAsync,
            SetDebugSettingsAsync = bridge.SetDebugSettingsAsync,
            SendCommandAsync = bridge.SendCommandAsync,
            SendPromptCommandAsync = bridge.SendPromptCommandAsync,
            RunMombotCommandAsync = bridge.RunMombotCommandAsync,
            RunScriptAsync = bridge.RunScriptAsync,
            StopScriptAsync = bridge.StopScriptAsync,
            ApproveActionAsync = bridge.ApproveActionAsync,
        });
        otherServer.ApplyOptions(options);
        Check(otherServer.IsRunning && otherServer.ListeningPort != server.ListeningPort,
            "Separate proxy listeners bound the same port");
        http.DefaultRequestHeaders.Authorization = new("Bearer", "lifecycle-test");
        using (var response = await http.PostAsync(otherServer.Endpoint,
            new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"mtc.getContext\"}",
                Encoding.UTF8, "application/json")))
        {
            response.EnsureSuccessStatusCode();
            using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Check(result.RootElement.GetProperty("result").GetProperty("gameName").GetString() == "other-proxy",
                "Second proxy returned the first proxy's context");
        }
        otherServer.Stop();
        await Healthy();
        portProbe.Stop();
        Console.WriteLine("PASS: separate proxy listeners route independently and one can stop without stopping the other");

        var listener = (HttpListener)typeof(MtcJsonRpcServer)
            .GetField("_listener", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(server)!;
        listener.Stop();
        Check(!server.IsRunning, "Dead listener still reported healthy");
        await Healthy();
        Console.WriteLine("PASS: unexpected listener/accept-loop termination self-recovers");

        server.Stop();
        await Task.Delay(5500);
        Check(!server.IsRunning, "Explicit stop was undone by recovery timer");
        for (int i = 0; i < 20; i++)
        {
            server.ApplyOptions(options);
            server.Stop();
        }
        server.ApplyOptions(options);
        await Healthy();
        server.ApplyOptions(new() { Enabled = false, Port = port });
        await Task.Delay(5500);
        Check(!server.IsRunning, "Disabled listener restarted itself");
        server.ApplyOptions(options);
        await Healthy();
        server.Dispose();
        await Task.Delay(100);
        Check(!server.IsRunning, "Disposed listener still running");
        Console.WriteLine("PASS: rapid restart, explicit stop, disable and disposal cancel listener recovery");
    }
}
