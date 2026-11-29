using System;
using System.Net;
using System.Net.WebSockets;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace MTC;

internal sealed class MtcJsonRpcServer : IDisposable
{
    private const int DefaultRecentEventLimit = 120;
    private const int MaxRecentEventLimit = 700;
    private const int SendQueueLimit = 512;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly MtcRpcBridge _bridge;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, MtcRpcWebSocketClient> _clients = [];

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private System.Threading.Timer? _recoveryTimer;
    private MtcJsonRpcServerOptions _options = new();
    private bool _disposed;

    public MtcJsonRpcServer(MtcRpcBridge bridge)
    {
        _bridge = bridge;
    }

    public bool IsRunning
    {
        get
        {
            lock (_sync)
                return IsRunningUnderLock();
        }
    }

    public string Endpoint
    {
        get
        {
            lock (_sync)
                return _options.Endpoint;
        }
    }

    public int ListeningPort
    {
        get
        {
            lock (_sync)
                return IsRunningUnderLock() ? _options.Port : 0;
        }
    }

    public bool HasSubscribedClients
    {
        get
        {
            lock (_sync)
                return _clients.Values.Any(client => client.Subscribed);
        }
    }

    public void ApplyOptions(MtcJsonRpcServerOptions options)
    {
        options = NormalizeOptions(options);
        lock (_sync)
        {
            if (_disposed)
                return;

            if (!options.Enabled)
            {
                _recoveryTimer?.Dispose();
                _recoveryTimer = null;
                StopUnderLock();
                _options = options;
                return;
            }

            bool needsRestart =
                !IsRunningUnderLock() ||
                !string.Equals(_options.BindAddress, options.BindAddress, StringComparison.OrdinalIgnoreCase) ||
                _options.Port != options.Port;

            _options = options;
            _recoveryTimer ??= new System.Threading.Timer(_ => RecoverListener(), null,
                TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
            if (!needsRestart)
                return;

            StopUnderLock();
            StartUnderLock(options);
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            _recoveryTimer?.Dispose();
            _recoveryTimer = null;
            StopUnderLock();
        }
    }

    private bool IsRunningUnderLock()
        => _listener?.IsListening == true && _listenTask is { IsCompleted: false } &&
           _cts?.IsCancellationRequested == false;

    private void RecoverListener()
    {
        lock (_sync)
        {
            if (_disposed || _recoveryTimer == null || !_options.Enabled || IsRunningUnderLock())
                return;
            StopUnderLock();
            try { StartUnderLock(_options); }
            catch (Exception ex)
            {
                TWXProxy.Core.GlobalModules.DebugLog($"[MTC.JsonRpc] listener recovery will retry: {ex.Message}\n");
            }
        }
    }

    private void StartUnderLock(MtcJsonRpcServerOptions options)
    {
        HttpListener? listener = null;
        MtcJsonRpcServerOptions boundOptions = options;
        for (int port = options.Port; port <= 65535; port++)
        {
            boundOptions = CopyWithPort(options, port);
            listener = new HttpListener();
            listener.Prefixes.Add(boundOptions.Endpoint);
            try
            {
                listener.Start();
                break;
            }
            catch (HttpListenerException ex) when (IsPortInUse(ex))
            {
                listener.Close();
                listener = null;
            }
            catch
            {
                listener.Close();
                throw;
            }
        }

        if (listener == null)
            throw new InvalidOperationException($"No available JSON-RPC port at or above {options.Port}.");

        _listener = listener;
        _options = boundOptions;
        var cts = new CancellationTokenSource();
        _cts = cts;
        CancellationToken token = cts.Token;
        _listenTask = Task.Run(() => ListenLoopAsync(listener, token));
        TWXProxy.Core.GlobalModules.DebugLog($"[MTC.JsonRpc] listening on {boundOptions.Endpoint}\n");
    }

    private static bool IsPortInUse(HttpListenerException ex)
        => ex.ErrorCode is 48 or 98 or 10048 or 183 ||
           ex.Message.Contains("Address already in use", StringComparison.OrdinalIgnoreCase) ||
           ex.Message.Contains("conflicts with an existing registration", StringComparison.OrdinalIgnoreCase);

    private static MtcJsonRpcServerOptions CopyWithPort(MtcJsonRpcServerOptions options, int port)
        => new()
        {
            Enabled = options.Enabled,
            BindAddress = options.BindAddress,
            Port = port,
            AuthToken = options.AuthToken,
            ApprovalLevel = options.ApprovalLevel,
        };

    private void StopUnderLock()
    {
        HttpListener? listener = _listener;
        CancellationTokenSource? cts = _cts;

        _listener = null;
        _cts = null;
        _listenTask = null;

        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        try { listener?.Close(); } catch { }
        cts?.Dispose();
        if (listener != null)
            TWXProxy.Core.GlobalModules.DebugLog($"[MTC.JsonRpc] stopped listener on {_options.Endpoint}\n");

        foreach (MtcRpcWebSocketClient client in _clients.Values.ToArray())
            client.Dispose();
        _clients.Clear();
    }

    private async Task ListenLoopAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (Exception ex)
            {
                TWXProxy.Core.GlobalModules.DebugLog($"[MTC.JsonRpc] accept failed: {ex}\n");
                continue;
            }

            _ = Task.Run(() => HandleContextAsync(context, cancellationToken), CancellationToken.None);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        try
        {
            if (string.Equals(context.Request.Url?.AbsolutePath, "/health", StringComparison.OrdinalIgnoreCase))
            {
                await WriteJsonAsync(context.Response, new
                {
                    ok = true,
                    service = "MTC JSON-RPC",
                    endpoint = Endpoint,
                }, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!IsAuthorized(context.Request))
            {
                context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
                context.Response.Headers["WWW-Authenticate"] = "Bearer";
                await WriteJsonAsync(context.Response, new { error = "unauthorized" }, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (context.Request.IsWebSocketRequest)
            {
                await HandleWebSocketAsync(context, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
                await WriteJsonAsync(context.Response, new { error = "POST or WebSocket required" }, cancellationToken).ConfigureAwait(false);
                return;
            }

            using var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8);
            string requestJson = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            string? responseJson = await DispatchJsonAsync(requestJson, client: null, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseJson))
            {
                context.Response.StatusCode = (int)HttpStatusCode.NoContent;
                context.Response.Close();
                return;
            }

            await WriteRawJsonAsync(context.Response, responseJson, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            TWXProxy.Core.GlobalModules.DebugLog($"[MTC.JsonRpc] request failed: {ex}\n");
            try
            {
                context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                await WriteJsonAsync(context.Response, new { error = ex.Message }, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private async Task HandleWebSocketAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        HttpListenerWebSocketContext wsContext = await context.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
        var client = new MtcRpcWebSocketClient(this, wsContext.WebSocket);
        lock (_sync)
            _clients[client.Id] = client;

        try
        {
            await client.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_sync)
                _clients.Remove(client.Id);
            client.Dispose();
        }
    }

    private bool IsAuthorized(HttpListenerRequest request)
    {
        string token = _options.AuthToken.Trim();
        if (string.IsNullOrWhiteSpace(token))
            return false;

        string? header = request.Headers["Authorization"];
        if (!string.IsNullOrWhiteSpace(header) &&
            header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(header[7..].Trim(), token, StringComparison.Ordinal))
        {
            return true;
        }

        string? queryToken = request.QueryString["token"];
        return !string.IsNullOrWhiteSpace(queryToken) &&
               string.Equals(queryToken.Trim(), token, StringComparison.Ordinal);
    }

    private async Task<string?> DispatchJsonAsync(string requestJson, MtcRpcWebSocketClient? client, CancellationToken cancellationToken)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(requestJson);
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                var responses = new List<JsonElement>();
                foreach (JsonElement request in root.EnumerateArray())
                {
                    JsonRpcResponseObject? response = await DispatchRequestAsync(request, client, cancellationToken).ConfigureAwait(false);
                    if (response == null)
                        continue;

                    responses.Add(JsonSerializer.SerializeToElement(response, JsonOptions));
                }

                return responses.Count == 0
                    ? null
                    : JsonSerializer.Serialize(responses, JsonOptions);
            }

            JsonRpcResponseObject? singleResponse = await DispatchRequestAsync(root, client, cancellationToken).ConfigureAwait(false);
            return singleResponse == null
                ? null
                : JsonSerializer.Serialize(singleResponse, JsonOptions);
        }
        catch (JsonException ex)
        {
            return JsonSerializer.Serialize(ErrorResponse(null, -32700, "Parse error", ex.Message), JsonOptions);
        }
    }

    private async Task<JsonRpcResponseObject?> DispatchRequestAsync(JsonElement request, MtcRpcWebSocketClient? client, CancellationToken cancellationToken)
    {
        if (request.ValueKind != JsonValueKind.Object)
            return ErrorResponse(null, -32600, "Invalid Request", "Request must be a JSON object.");

        object? id = null;
        bool hasId = request.TryGetProperty("id", out JsonElement idElement);
        if (hasId)
            id = ReadJsonRpcId(idElement);

        try
        {
            if (!request.TryGetProperty("jsonrpc", out JsonElement jsonRpcElement) ||
                jsonRpcElement.GetString() != "2.0" ||
                !request.TryGetProperty("method", out JsonElement methodElement) ||
                methodElement.ValueKind != JsonValueKind.String)
            {
                return hasId ? ErrorResponse(id, -32600, "Invalid Request", null) : null;
            }

            string method = methodElement.GetString() ?? string.Empty;
            JsonElement? parameters = request.TryGetProperty("params", out JsonElement paramsElement)
                ? paramsElement
                : null;

            object? result = await InvokeMethodAsync(method, parameters, client, cancellationToken).ConfigureAwait(false);
            return hasId
                ? new JsonRpcResponseObject { Id = id, Result = result }
                : null;
        }
        catch (MtcRpcException ex)
        {
            return hasId ? ErrorResponse(id, ex.Code, ex.Message, ex.DataObject) : null;
        }
        catch (Exception ex)
        {
            TWXProxy.Core.GlobalModules.DebugLog($"[MTC.JsonRpc] dispatch failed: {ex}\n");
            return hasId ? ErrorResponse(id, -32603, "Internal error", ex.Message) : null;
        }
    }

    private async Task<object?> InvokeMethodAsync(string method, JsonElement? parameters, MtcRpcWebSocketClient? client, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        switch (method)
        {
            case "rpc.discover":
            case "mtc.getCapabilities":
                return BuildCapabilities();

            case "mtc.getContext":
            {
                int eventCount = ReadInt(parameters, "recentEventCount", 80, 0, MaxRecentEventLimit);
                return await _bridge.GetContextAsync(eventCount).ConfigureAwait(false);
            }

            case "mtc.getCopilotRecommendation":
            {
                int eventCount = ReadInt(parameters, "recentEventCount", 80, 0, MaxRecentEventLimit);
                GameAgentContextSnapshot context = await _bridge.GetContextAsync(eventCount).ConfigureAwait(false);
                return context.CopilotRecommendation;
            }

            case "mtc.getRecentEvents":
            {
                int limit = ReadInt(parameters, "limit", DefaultRecentEventLimit, 1, MaxRecentEventLimit);
                bool includeAnsi = ReadBool(parameters, "includeAnsi", false);
                return await _bridge.GetRecentEventsAsync(limit, includeAnsi).ConfigureAwait(false);
            }

            case "mtc.querySector":
            case "mtc.getSector":
            {
                int sector = ReadInt(parameters, "sector", 0, 1, int.MaxValue);
                GameAgentSectorSnapshot? snapshot = await _bridge.QuerySectorAsync(sector).ConfigureAwait(false);
                if (snapshot == null)
                    throw new MtcRpcException(-32005, $"Sector {sector} is not available in the compact MTC snapshot.");
                return snapshot;
            }

            case "mtc.listScripts":
                return await _bridge.ListScriptsAsync().ConfigureAwait(false);

            case "mtc.getPort":
            {
                string gameName = ReadString(parameters, "gameName", required: true);
                int sector = ReadInt(parameters, "sector", 0, 1, int.MaxValue);
                if (_bridge.GetPortAsync == null)
                    throw new MtcRpcException(-32601, "Direct port access is unavailable.");
                return await _bridge.GetPortAsync(gameName, sector).ConfigureAwait(false);
            }

            case "mtc.updatePort":
            {
                var request = MtcRpcPortUpdate.Parse(parameters);
                if (_bridge.GetPortAsync == null || _bridge.UpdatePortAsync == null)
                    throw new MtcRpcException(-32601, "Direct port updates are unavailable.");
                var target = await _bridge.GetPortAsync(request.GameName, request.Sector).ConfigureAwait(false);
                request.ExpectedBuildTime ??= target.BuildTime;
                if (target.BuildTime != request.ExpectedBuildTime)
                    throw new MtcRpcException(-32005, "Port construction time no longer matches expectedBuildTime.");
                await EnsureActionAllowedAsync("Update port database", $"{request.GameName}\nSector {request.Sector}: buildTime {target.BuildTime} -> {request.BuildTime}").ConfigureAwait(false);
                return await _bridge.UpdatePortAsync(request).ConfigureAwait(false);
            }

            case "mtc.getDebugSettings":
                return await _bridge.GetDebugSettingsAsync(TryReadString(parameters, "gameName")).ConfigureAwait(false);

            case "mtc.setDebugSettings":
            {
                var patch = MtcRpcDebugSettings.ParsePatch(parameters);
                // Resolve the target before approval so switching tabs while the
                // dialog is open cannot redirect the update into another game.
                var target = await _bridge.GetDebugSettingsAsync(TryReadString(parameters, "gameName")).ConfigureAwait(false);
                await EnsureActionAllowedAsync("Change debug settings",
                    target.GameName + "\n" + string.Join("\n", patch.Select(p => $"{p.Key}: {p.Value}"))).ConfigureAwait(false);
                return await _bridge.SetDebugSettingsAsync(target.GameName, patch).ConfigureAwait(false);
            }

            case "mtc.subscribe":
                if (client == null)
                    throw new MtcRpcException(-32006, "Subscriptions require a WebSocket connection.");
                client.Subscribed = true;
                return new { subscribed = true };

            case "mtc.unsubscribe":
                if (client == null)
                    throw new MtcRpcException(-32006, "Subscriptions require a WebSocket connection.");
                client.Subscribed = false;
                return new { subscribed = false };

            case "mtc.proposeCommand":
            {
                string command = ReadString(parameters, "command", required: true);
                return GameAgentToolRegistry.ProposeCommand(command);
            }

            case "mtc.sendCommand":
            {
                string command = ReadString(parameters, "command", required: true);
                bool appendEnter = ReadBool(parameters, "appendEnter", true);
                await EnsureActionAllowedAsync("Send command", command).ConfigureAwait(false);
                return await _bridge.SendCommandAsync(command, appendEnter).ConfigureAwait(false);
            }

            case "mtc.sendPromptCommand":
            {
                var command = TryReadString(parameters, "command");
                if (string.IsNullOrEmpty(command))
                    throw new MtcRpcException(-32602, "A nonempty command is required (CR is allowed).");
                var gameName = ReadString(parameters, "gameName", required: true);
                var prompt = ReadString(parameters, "prompt", required: true);
                var timestamp = ReadString(parameters, "promptTimestamp", required: true);
                if (!DateTimeOffset.TryParse(timestamp, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var promptTimestamp))
                    throw new MtcRpcException(-32602, "promptTimestamp must be an ISO timestamp.");
                if (_bridge.SendPromptCommandAsync == null)
                    throw new MtcRpcException(-32601, "Guarded prompt commands are unavailable.");
                var request = new MtcRpcPromptCommand
                {
                    GameName = gameName, Prompt = prompt, PromptTimestamp = promptTimestamp,
                    Command = command, AppendEnter = ReadBool(parameters, "appendEnter", false),
                };
                await EnsureActionAllowedAsync("Respond to game prompt", gameName + "\n" + command).ConfigureAwait(false);
                return await _bridge.SendPromptCommandAsync(request).ConfigureAwait(false);
            }

            case "mtc.runMombotCommand":
            {
                string command = ReadString(parameters, "command", required: true);
                await EnsureActionAllowedAsync("Run mombot command", command).ConfigureAwait(false);
                return await _bridge.RunMombotCommandAsync(command).ConfigureAwait(false);
            }

            case "mtc.runScript":
            {
                string script = ReadString(parameters, "script", required: true);
                await EnsureActionAllowedAsync("Run script", script).ConfigureAwait(false);
                return await _bridge.RunScriptAsync(script).ConfigureAwait(false);
            }

            case "mtc.stopScript":
            {
                int? id = TryReadInt(parameters, "id", 0, int.MaxValue);
                string? name = TryReadString(parameters, "name");
                if (id == null && string.IsNullOrWhiteSpace(name))
                    throw new MtcRpcException(-32602, "Either id or name is required.");

                await EnsureActionAllowedAsync("Stop script", id?.ToString() ?? name ?? string.Empty).ConfigureAwait(false);
                return await _bridge.StopScriptAsync(id, name).ConfigureAwait(false);
            }

            default:
                throw new MtcRpcException(-32601, "Method not found", method);
        }
    }

    private object BuildCapabilities()
    {
        MtcJsonRpcServerOptions options = _options;
        return new
        {
            schema = "mtc.rpc.v1",
            protocol = "json-rpc-2.0",
            transport = new[] { "http-post", "websocket" },
            endpoint = options.Endpoint,
            actionApprovalLevel = MtcRpcApprovalLevels.ToPreferenceValue(options.ApprovalLevel),
            eventSequence = true,
            scriptStoppedEvents = true,
            debugSettings = MtcRpcDebugSettings.Names,
            writablePortFields = new[] { "buildTime" },
            methods = new[]
            {
                "rpc.discover",
                "mtc.getCapabilities",
                "mtc.getContext",
                "mtc.getCopilotRecommendation",
                "mtc.getRecentEvents",
                "mtc.querySector",
                "mtc.getSector",
                "mtc.getPort",
                "mtc.updatePort",
                "mtc.listScripts",
                "mtc.getDebugSettings",
                "mtc.setDebugSettings",
                "mtc.subscribe",
                "mtc.unsubscribe",
                "mtc.proposeCommand",
                "mtc.sendCommand",
                "mtc.sendPromptCommand",
                "mtc.runMombotCommand",
                "mtc.runScript",
                "mtc.stopScript",
            },
        };
    }

    private async Task EnsureActionAllowedAsync(string action, string details)
    {
        MtcRpcApprovalLevel approvalLevel = _options.ApprovalLevel;
        if (approvalLevel == MtcRpcApprovalLevel.ReadOnly)
            throw new MtcRpcException(-32002, "JSON-RPC actions are disabled by the current approval level.");

        if (approvalLevel == MtcRpcApprovalLevel.FullAutomation)
            return;

        bool approved = await _bridge.ApproveActionAsync(action, details).ConfigureAwait(false);
        if (!approved)
            throw new MtcRpcException(-32003, "Action rejected by player approval.");
    }

    private void OnGameAgentEventRecorded(GameAgentEvent evt)
    {
        MtcRpcWebSocketClient[] clients;
        lock (_sync)
            clients = _clients.Values.ToArray();

        foreach (MtcRpcWebSocketClient client in clients)
            client.EnqueueEvent(evt);
    }

    public void PublishGameAgentEvent(GameAgentEvent evt)
        => OnGameAgentEventRecorded(evt);

    internal void PublishScriptStopped(string gameName, TWXProxy.Core.ScriptStoppedEventArgs stopped)
    {
        if (!HasSubscribedClients)
            return;

        OnGameAgentEventRecorded(new GameAgentEvent
        {
            GameName = gameName,
            Kind = GameAgentEventKind.ScriptStopped,
            Metadata = new Dictionary<string, string>
            {
                ["eventType"] = "scriptStopped",
                ["name"] = string.IsNullOrEmpty(stopped.Name) ? Path.GetFileName(stopped.Reference) : stopped.Name,
                ["reference"] = stopped.Reference,
                ["isSystemScript"] = stopped.IsSystemScript ? "true" : "false",
                ["isBot"] = stopped.IsBot ? "true" : "false",
            },
        });
    }

    private static JsonRpcResponseObject ErrorResponse(object? id, int code, string message, object? data)
        => new()
        {
            Id = id,
            Error = new JsonRpcErrorObject
            {
                Code = code,
                Message = message,
                Data = data,
            },
        };

    private static object? ReadJsonRpcId(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number when element.TryGetInt64(out long longValue) => longValue,
            JsonValueKind.Number when element.TryGetDouble(out double doubleValue) => doubleValue,
            JsonValueKind.Null => null,
            _ => element.GetRawText(),
        };

    private static int ReadInt(JsonElement? parameters, string name, int defaultValue, int min, int max)
        => TryReadInt(parameters, name, min, max) ?? defaultValue;

    private static int? TryReadInt(JsonElement? parameters, string name, int min, int max)
    {
        if (!TryGetParam(parameters, name, out JsonElement value))
            return null;

        int parsed;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out parsed))
            return Math.Clamp(parsed, min, max);
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out parsed))
            return Math.Clamp(parsed, min, max);

        throw new MtcRpcException(-32602, $"Parameter '{name}' must be an integer.");
    }

    private static bool ReadBool(JsonElement? parameters, string name, bool defaultValue)
    {
        if (!TryGetParam(parameters, name, out JsonElement value))
            return defaultValue;
        if (value.ValueKind == JsonValueKind.True)
            return true;
        if (value.ValueKind == JsonValueKind.False)
            return false;
        if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out bool parsed))
            return parsed;

        throw new MtcRpcException(-32602, $"Parameter '{name}' must be a boolean.");
    }

    private static string ReadString(JsonElement? parameters, string name, bool required)
    {
        string? value = TryReadString(parameters, name);
        if (required && string.IsNullOrWhiteSpace(value))
            throw new MtcRpcException(-32602, $"Parameter '{name}' is required.");
        return value ?? string.Empty;
    }

    private static string? TryReadString(JsonElement? parameters, string name)
    {
        if (!TryGetParam(parameters, name, out JsonElement value))
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new MtcRpcException(-32602, $"Parameter '{name}' must be a string.");
        return value.GetString();
    }

    private static bool TryGetParam(JsonElement? parameters, string name, out JsonElement value)
    {
        value = default;
        if (parameters == null)
            return false;

        JsonElement element = parameters.Value;
        if (element.ValueKind != JsonValueKind.Object)
            throw new MtcRpcException(-32602, "Named params object is required.");

        return element.TryGetProperty(name, out value);
    }

    private static MtcJsonRpcServerOptions NormalizeOptions(MtcJsonRpcServerOptions options)
    {
        string bindAddress = string.IsNullOrWhiteSpace(options.BindAddress)
            ? "127.0.0.1"
            : options.BindAddress.Trim();

        int port = options.Port is >= 1024 and <= 65535 ? options.Port : 7623;
        return new MtcJsonRpcServerOptions
        {
            Enabled = options.Enabled,
            BindAddress = bindAddress,
            Port = port,
            AuthToken = options.AuthToken.Trim(),
            ApprovalLevel = options.ApprovalLevel,
        };
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, object payload, CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(payload, JsonOptions);
        await WriteRawJsonAsync(response, json, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteRawJsonAsync(HttpListenerResponse response, string json, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        response.ContentType = "application/json; charset=utf-8";
        response.ContentEncoding = Encoding.UTF8;
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        response.Close();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            _recoveryTimer?.Dispose();
            _recoveryTimer = null;
            StopUnderLock();
        }
    }

    private sealed class MtcRpcWebSocketClient : IDisposable
    {
        private readonly MtcJsonRpcServer _server;
        private readonly WebSocket _socket;
        private readonly Channel<object> _sendQueue = Channel.CreateBounded<object>(
            new BoundedChannelOptions(SendQueueLimit)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            });

        private volatile bool _disposed;
        private volatile bool _subscribed;

        public MtcRpcWebSocketClient(MtcJsonRpcServer server, WebSocket socket)
        {
            _server = server;
            _socket = socket;
        }

        public Guid Id { get; } = Guid.NewGuid();
        public bool Subscribed
        {
            get => _subscribed;
            set => _subscribed = value;
        }

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            Task sendTask = Task.Run(() => SendLoopAsync(cancellationToken), CancellationToken.None);
            try
            {
                await ReceiveLoopAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _sendQueue.Writer.TryComplete();
                try { await sendTask.ConfigureAwait(false); } catch { }
            }
        }

        public void EnqueueEvent(GameAgentEvent evt)
        {
            lock (_eventSync)
            {
                if (!Subscribed || _disposed)
                    return;

                var notification = new
                {
                    jsonrpc = "2.0",
                    method = "mtc.event",
                    sequence = ++_eventSequence,
                    @params = evt,
                };
                _sendQueue.Writer.TryWrite(notification);
            }
        }

        private readonly object _eventSync = new();
        private long _eventSequence;

        private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
        {
            var buffer = new byte[16 * 1024];
            while (_socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await CloseAsync(cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    message.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text)
                    continue;

                string requestJson = Encoding.UTF8.GetString(message.ToArray());
                string? responseJson = await _server.DispatchJsonAsync(requestJson, this, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(responseJson))
                    _sendQueue.Writer.TryWrite(responseJson);
            }
        }

        private async Task SendLoopAsync(CancellationToken cancellationToken)
        {
            await foreach (object message in _sendQueue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (_socket.State != WebSocketState.Open)
                    break;

                // Keep serialization off the game receive path.
                byte[] bytes = message is string response
                    ? Encoding.UTF8.GetBytes(response)
                    : JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
                await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task CloseAsync(CancellationToken cancellationToken)
        {
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "closed", cancellationToken).ConfigureAwait(false);
        }

        public void Dispose()
        {
            _disposed = true;
            _sendQueue.Writer.TryComplete();
            try { _socket.Dispose(); } catch { }
        }
    }
}
