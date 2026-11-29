using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MTC;
using TWXProxy.Core;

static class PortUpdateTests
{
    public static async Task Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "mtc-port-rpc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        const string game = "rpc-port-test";
        string path = Path.Combine(directory, game + ".xdb");
        using var database = new ModDatabase();
        database.CreateDatabase(path, new DataHeader { Sectors = 40, CommandChar = '$' });
        SectorData sector = database.GetSector(12)!;
        sector.SectorPort = new Port { Name = "Betazed", ClassIndex = 4, BuildTime = 5 };
        sector.SectorPort.ProductAmount[ProductType.Equipment] = 1000;
        sector.SectorPort.ProductPercent[ProductType.Equipment] = 100;
        sector.SectorPort.BuyProduct[ProductType.Equipment] = true;
        sector.Fighters.Quantity = 17;
        database.SaveSector(sector);
        database.SaveDatabase();
        int writes = 0, approvals = 0;
        bool approve = true, closeDuringApproval = false, changeDuringApproval = false;
        string selectedGame = game;
        var bridge = new MtcRpcBridge
        {
            GetContextAsync = _ => Task.FromResult(new GameAgentContextSnapshot()),
            GetRecentEventsAsync = (_, _) => Task.FromResult<IReadOnlyList<GameAgentEvent>>([]),
            QuerySectorAsync = _ => Task.FromResult<GameAgentSectorSnapshot?>(null),
            GetPortAsync = (name, number) => Task.FromResult(MtcRpcPortData.Read(database, game, name, number)),
            UpdatePortAsync = request =>
            {
                if (closeDuringApproval) throw new MtcRpcException(-32005, "Owner closed");
                var result = MtcRpcPortData.Update(database, game, request);
                writes++;
                return Task.FromResult(result);
            },
            ListScriptsAsync = () => Task.FromResult<IReadOnlyList<GameAgentRunningScriptSnapshot>>([]),
            GetDebugSettingsAsync = _ => throw new Exception("Unexpected debug call"),
            SetDebugSettingsAsync = (_, _) => throw new Exception("Unexpected debug call"),
            SendCommandAsync = (_, _) => throw new Exception("Port edits must not send game input"),
            RunMombotCommandAsync = _ => throw new Exception("Port edits must not run bot commands"),
            RunScriptAsync = _ => throw new Exception("Port edits must not start scripts"),
            StopScriptAsync = (_, _) => throw new Exception("Port edits must not stop scripts"),
            ApproveActionAsync = (_, _) =>
            {
                approvals++;
                selectedGame = "other-game";
                if (changeDuringApproval) sector.SectorPort.BuildTime = 9;
                return Task.FromResult(approve);
            },
        };
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        using var server = new MtcJsonRpcServer(bridge);
        void Permissions(MtcRpcApprovalLevel permission) => server.ApplyOptions(new()
        {
            Enabled = true, BindAddress = "127.0.0.1", Port = port, AuthToken = "port-test", ApprovalLevel = permission,
        });
        Permissions(MtcRpcApprovalLevel.ReadOnly);
        using var http = new HttpClient { BaseAddress = new Uri(server.Endpoint), Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.Authorization = new("Bearer", "port-test");
        async Task<JsonElement> Call(string method, string parameters)
        {
            using var response = await http.PostAsync("", new StringContent($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\",\"params\":{parameters}}}", Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.Clone();
        }
        void Check(bool value, string message) { if (!value) throw new Exception(message); }
        string update = "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":0,\"expectedBuildTime\":5}";
        try
        {
            var discovery = (await Call("rpc.discover", "{}")).GetProperty("result");
            Check(discovery.GetProperty("methods").EnumerateArray().Any(v => v.GetString() == "mtc.updatePort"), "Missing port setter discovery");
            var read = (await Call("mtc.getPort", "{\"gameName\":\"rpc-port-test\",\"sector\":12}")).GetProperty("result");
            Check(read.GetProperty("buildTime").GetByte() == 5 && read.GetProperty("equipment").GetInt32() == 1000 && approvals == 0, "Read-only port query required approval or lost data");
            Check((await Call("mtc.updatePort", update)).GetProperty("error").GetProperty("code").GetInt32() == -32002 && writes == 0, "Read-only mode permitted a port edit");
            Permissions(MtcRpcApprovalLevel.ApproveActions);
            approve = false;
            Check((await Call("mtc.updatePort", update)).GetProperty("error").GetProperty("code").GetInt32() == -32003 && writes == 0, "Declined edit changed a port");
            approve = true;
            var changed = (await Call("mtc.updatePort", update)).GetProperty("result");
            Check(selectedGame == "other-game" && writes == 1 && changed.GetProperty("buildTime").GetInt32() == 0, "Tab selection redirected or prevented owner-bound update");
            Check(sector.SectorPort.Name == "Betazed" && sector.SectorPort.ClassIndex == 4 && sector.SectorPort.ProductAmount[ProductType.Equipment] == 1000 && sector.SectorPort.BuyProduct[ProductType.Equipment] && sector.Fighters.Quantity == 17, "Port update changed unrelated fields");
            using (var reopened = new ModDatabase())
            {
                reopened.OpenDatabase(path);
                Check(reopened.GetSector(12)!.SectorPort!.BuildTime == 0, "Port edit did not persist immediately");
            }
            var readback = (await Call("mtc.getPort", "{\"gameName\":\"rpc-port-test\",\"sector\":12}")).GetProperty("result");
            Check(readback.GetProperty("buildTime").GetInt32() == 0, "Live readback missed the edit");

            foreach (string bad in new[]
            {
                "{}", "[]", "{\"gameName\":\"rpc-port-test\",\"sector\":12}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":-1}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":256}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":\"0\"}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":0.5}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":\"12\",\"buildTime\":0}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":0,\"buildTime\":0}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":41,\"buildTime\":0}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":0,\"name\":\"Changed\"}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":0,\"buildTime\":1}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":0,\"expectedBuildTime\":null}",
            }) Check((await Call("mtc.updatePort", bad)).GetProperty("error").GetProperty("code").GetInt32() == -32602 && writes == 1, "Invalid edit was not rejected before mutation: " + bad);
            foreach (string bad in new[]
            {
                update,
                "{\"gameName\":\"other-game\",\"sector\":12,\"buildTime\":0}",
                "{\"gameName\":\"rpc-port-test\",\"sector\":13,\"buildTime\":0}",
            }) Check((await Call("mtc.updatePort", bad)).GetProperty("error").GetProperty("code").GetInt32() == -32005 && writes == 1, "Stale, cross-game or missing-port edit was not rejected");
            sector.SectorPort.BuildTime = 5;
            closeDuringApproval = true;
            Check((await Call("mtc.updatePort", update)).GetProperty("error").GetProperty("code").GetInt32() == -32005 && writes == 1, "Closed owner accepted an edit");
            closeDuringApproval = false;
            changeDuringApproval = true;
            Check((await Call("mtc.updatePort", update)).GetProperty("error").GetProperty("code").GetInt32() == -32005 && writes == 1 && sector.SectorPort.BuildTime == 9, "Approval-time database change was overwritten");
            changeDuringApproval = false;
            Permissions(MtcRpcApprovalLevel.FullAutomation);
            int before = approvals;
            var automated = await Call("mtc.updatePort", "{\"gameName\":\"rpc-port-test\",\"sector\":12,\"buildTime\":0}");
            Check(automated.TryGetProperty("result", out _) && approvals == before && writes == 2, "Full automation required approval or failed");
            Console.WriteLine("PASS: port RPC get/update, immediate persistence/readback, field isolation, validation, stale-write guard, owner binding and all approval levels; no game input");
        }
        finally
        {
            database.CloseDatabase();
            Directory.Delete(directory, true);
        }
    }
}
