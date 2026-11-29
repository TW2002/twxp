using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Core = TWXProxy.Core;

namespace MTC;

public partial class MainWindow
{
    private EmbeddedGameConfig? GetJsonRpcGameConfig(MtcTabPrototype tab)
        => ReferenceEquals(tab, _boundMtcTab) ? _embeddedGameConfig : tab.EmbeddedGameConfig;

    private List<object> BuildProxyJsonRpcMenuItems(MtcTabPrototype tab)
    {
        EmbeddedGameConfig? config = GetJsonRpcGameConfig(tab);
        EmbeddedMtcJsonRpcConfig prefs = config?.Mtc?.JsonRpc ?? new EmbeddedMtcJsonRpcConfig();
        bool running = tab.JsonRpcServer?.IsRunning == true;
        var toggle = new MenuItem
        {
            Header = running ? "_Stop JSON-RPC" : "_Start JSON-RPC",
            IsEnabled = config != null,
        };
        toggle.Click += (_, _) => ToggleProxyJsonRpc(tab);

        var port = new MenuItem { Header = EscapeMenuHeaderText($"Port: {prefs.Port}..."), IsEnabled = config != null };
        port.Click += (_, _) => _ = EditProxyJsonRpcPortAsync(tab);
        var bind = new MenuItem { Header = EscapeMenuHeaderText($"Bind: {prefs.BindAddress}..."), IsEnabled = config != null };
        bind.Click += (_, _) => _ = EditProxyJsonRpcBindAsync(tab);
        var token = new MenuItem { Header = "Bearer _Token...", IsEnabled = config != null };
        token.Click += (_, _) => _ = EditProxyJsonRpcTokenAsync(tab);
        var regenerate = new MenuItem { Header = "_Regenerate Token", IsEnabled = config != null };
        regenerate.Click += (_, _) => _ = SaveProxyJsonRpcSettingAsync(tab, p =>
            p.AuthToken = AppPreferences.GenerateJsonRpcAuthToken());

        var approval = new MenuItem { Header = "_Approval Level", IsEnabled = config != null };
        approval.ItemsSource = new[]
        {
            ApprovalItem("Read only", MtcRpcApprovalLevels.ReadOnly),
            ApprovalItem("Approve actions", MtcRpcApprovalLevels.ApproveActions),
            ApprovalItem("Full automation", MtcRpcApprovalLevels.FullAutomation),
        };
        MenuItem ApprovalItem(string label, string value)
        {
            var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio,
                IsChecked = MtcRpcApprovalLevels.Normalize(prefs.ApprovalLevel) == value };
            item.Click += (_, _) => _ = SaveProxyJsonRpcSettingAsync(tab, p => p.ApprovalLevel = value);
            return item;
        }

        return
        [
            new MenuItem { Header = running ? tab.JsonRpcServer!.Endpoint :
                string.IsNullOrEmpty(tab.JsonRpcLastError) ? "Not listening" : tab.JsonRpcLastError, IsEnabled = false },
            new Separator(), toggle, new Separator(), bind, port, token, regenerate, approval,
        ];
    }

    private void ShowCommandDeckProxyMenu(MtcTabPrototype tab, Button anchor)
    {
        var menu = new ContextMenu { ItemsSource = BuildProxyJsonRpcMenuItems(tab) };
        menu.Open(anchor);
    }

    private void ToggleProxyJsonRpc(MtcTabPrototype tab)
    {
        EmbeddedGameConfig? config = GetJsonRpcGameConfig(tab);
        if (config == null || !tab.IsLiveSession || Volatile.Read(ref tab.Closed) != 0)
            return;
        tab.JsonRpcEnabled = tab.JsonRpcServer?.IsRunning != true;
        tab.JsonRpcGameName = config.Name;
        ApplyJsonRpcPreferences();
        if (!string.IsNullOrEmpty(tab.JsonRpcLastError))
            _ = ShowMessageAsync("JSON-RPC", tab.JsonRpcLastError);
        RefreshCommandDeckMetadata();
        UpdateTerminalLiveSelector();
        RebuildProxyMenu();
    }

    private async Task EditProxyJsonRpcPortAsync(MtcTabPrototype tab)
    {
        EmbeddedGameConfig? config = GetJsonRpcGameConfig(tab);
        if (config == null) return;
        config.Mtc ??= new EmbeddedMtcConfig();
        config.Mtc.JsonRpc ??= new EmbeddedMtcJsonRpcConfig();
        string? value = await ShowTextPromptAsync("JSON-RPC Port", "Port for this proxy", config.Mtc.JsonRpc.Port.ToString(), "Save");
        if (value == null) return;
        if (!ReferenceEquals(config, GetJsonRpcGameConfig(tab))) return;
        if (!int.TryParse(value, out int port) || port is < 1024 or > 65535)
        {
            await ShowMessageAsync("JSON-RPC Port", "Enter a port from 1024 to 65535.");
            return;
        }
        await SaveProxyJsonRpcSettingAsync(tab, prefs => prefs.Port = port);
    }

    private async Task EditProxyJsonRpcBindAsync(MtcTabPrototype tab)
    {
        EmbeddedGameConfig? config = GetJsonRpcGameConfig(tab);
        if (config == null) return;
        config.Mtc ??= new EmbeddedMtcConfig();
        config.Mtc.JsonRpc ??= new EmbeddedMtcJsonRpcConfig();
        string? value = await ShowTextPromptAsync("JSON-RPC Bind Address", "Address for this proxy",
            config.Mtc.JsonRpc.BindAddress, "Save");
        if (value == null) return;
        if (!ReferenceEquals(config, GetJsonRpcGameConfig(tab))) return;
        await SaveProxyJsonRpcSettingAsync(tab, prefs =>
            prefs.BindAddress = AppPreferences.NormalizeJsonRpcBindAddress(value));
    }

    private async Task EditProxyJsonRpcTokenAsync(MtcTabPrototype tab)
    {
        EmbeddedGameConfig? config = GetJsonRpcGameConfig(tab);
        if (config == null) return;
        config.Mtc ??= new EmbeddedMtcConfig();
        config.Mtc.JsonRpc ??= new EmbeddedMtcJsonRpcConfig();
        string? value = await ShowTextPromptAsync("JSON-RPC Token", "Bearer token for this proxy",
            config.Mtc.JsonRpc.AuthToken, "Save");
        if (value == null) return;
        if (!ReferenceEquals(config, GetJsonRpcGameConfig(tab))) return;
        await SaveProxyJsonRpcSettingAsync(tab, prefs => prefs.AuthToken = AppPreferences.NormalizeJsonRpcAuthToken(value));
    }

    private async Task SaveProxyJsonRpcSettingAsync(MtcTabPrototype tab, Action<EmbeddedMtcJsonRpcConfig> change)
    {
        EmbeddedGameConfig? config = GetJsonRpcGameConfig(tab);
        if (config == null) return;
        config.Mtc ??= new EmbeddedMtcConfig();
        config.Mtc.JsonRpc ??= new EmbeddedMtcJsonRpcConfig();
        change(config.Mtc.JsonRpc);
        try
        {
            ApplyJsonRpcPreferences();
            await SaveEmbeddedGameConfigAsync(NormalizeGameName(config.Name), config);
            if (!string.IsNullOrEmpty(tab.JsonRpcLastError))
                await ShowMessageAsync("JSON-RPC", tab.JsonRpcLastError);
        }
        catch (Exception ex)
        {
            Core.GlobalModules.DebugLog($"[MTC.JsonRpc] failed to save proxy settings: {ex}\n");
            await ShowMessageAsync("JSON-RPC", ex.Message);
        }
        RefreshCommandDeckMetadata();
        RebuildProxyMenu();
    }
}
