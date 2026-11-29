using System.Globalization;
using System.Xml.Linq;

namespace MTC;

public partial class AppPreferences
{
    internal const string GameAgentComputeAuto = "auto";
    internal const string GameAgentComputeCpu = "cpu";
    internal string GameAgentCompute { get; set; } = GameAgentComputeAuto;

    private string GameAgentSettingsPath => Path.Combine(
        string.IsNullOrWhiteSpace(ProgramDirectory) ? AppPaths.ProgramDir : ProgramDirectory, "mtc-assistant.xml");

    internal void ReloadGameAgentPreferences()
    {
        if (string.IsNullOrWhiteSpace(ProgramDirectory))
            return;
        try
        {
            if (XDocument.Load(GameAgentSettingsPath).Root is { } settings && settings.Name == "GameAgent")
                ReadGameAgentSettings(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            // Keep the already loaded settings when the shared file is not available.
        }
    }

    internal AppPreferences CreateGameAgentDraft()
    {
        ReloadGameAgentPreferences();
        var draft = new AppPreferences { ProgramDirectory = ProgramDirectory };
        draft.ReadGameAgentSettings(BuildGameAgentSettings());
        return draft;
    }

    internal void SaveGameAgentPreferences(AppPreferences draft)
    {
        var settings = draft.BuildGameAgentSettings();
        string path = GameAgentSettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temporary, options))
                settings.Save(stream);
            File.Move(temporary, path, overwrite: true);
            ReadGameAgentSettings(settings);
        }
        finally { File.Delete(temporary); }
    }

    private XElement BuildGameAgentSettings() => new("GameAgent",
        new XElement("Provider", NormalizeGameAgentProvider(GameAgentProvider)),
        new XElement("LmStudioEndpoint", NormalizeGameAgentEndpoint(GameAgentLmStudioEndpoint)),
        new XElement("LmStudioPort", NormalizeGameAgentPort(GameAgentLmStudioPort, 1234)),
        new XElement("OllamaPort", NormalizeGameAgentPort(GameAgentOllamaPort, 11434)),
        new XElement("TwxdbPort", NormalizeGameAgentPort(GameAgentTwxdbPort, TwxdbAssistantService.DefaultPort)),
        new XElement("FullAutomation", GameAgentFullAutomation),
        new XElement("Compute", NormalizeGameAgentCompute(GameAgentCompute)),
        new XElement("OpenAiApiKey", GameAgentOpenAiApiKey),
        new XElement("AnthropicApiKey", GameAgentAnthropicApiKey),
        new XElement("OpenRouterApiKey", GameAgentOpenRouterApiKey),
        new XElement("ContextLimitCharacters", NormalizeGameAgentContextLimit(GameAgentContextLimitCharacters)),
        new XElement("ProviderModels", GameAgentProviderModels
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new XElement("Model", new XAttribute("Provider", NormalizeGameAgentProvider(pair.Key)), pair.Value.Trim()))));

    private void ReadGameAgentSettings(XElement settings)
    {
        GameAgentProvider = NormalizeGameAgentProvider((string?)settings.Element("Provider"));
        GameAgentLmStudioEndpoint = NormalizeGameAgentEndpoint((string?)settings.Element("LmStudioEndpoint"));
        GameAgentLmStudioPort = ReadPort("LmStudioPort", 1234);
        GameAgentOllamaPort = ReadPort("OllamaPort", 11434);
        GameAgentTwxdbPort = ReadPort("TwxdbPort", TwxdbAssistantService.DefaultPort);
        GameAgentFullAutomation = bool.TryParse((string?)settings.Element("FullAutomation"), out bool fullAutomation) &&
            fullAutomation;
        GameAgentCompute = NormalizeGameAgentCompute((string?)settings.Element("Compute"));
        GameAgentOpenAiApiKey = ((string?)settings.Element("OpenAiApiKey") ?? string.Empty).Trim();
        GameAgentAnthropicApiKey = ((string?)settings.Element("AnthropicApiKey") ?? string.Empty).Trim();
        GameAgentOpenRouterApiKey = ((string?)settings.Element("OpenRouterApiKey") ?? string.Empty).Trim();
        GameAgentContextLimitCharacters = int.TryParse((string?)settings.Element("ContextLimitCharacters"),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int limit) ? NormalizeGameAgentContextLimit(limit) : 32768;
        GameAgentProviderModels.Clear();
        foreach (XElement model in settings.Element("ProviderModels")?.Elements("Model") ?? [])
            if (!string.IsNullOrWhiteSpace(model.Value))
                GameAgentProviderModels[NormalizeGameAgentProvider((string?)model.Attribute("Provider"))] = model.Value.Trim();

        int ReadPort(string name, int fallback) => int.TryParse((string?)settings.Element(name),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) ? NormalizeGameAgentPort(port, fallback) : fallback;
    }

    internal static string NormalizeGameAgentCompute(string? mode) => string.Equals(mode, GameAgentComputeCpu, StringComparison.OrdinalIgnoreCase)
        ? GameAgentComputeCpu : GameAgentComputeAuto;

    internal string ResolveGameAgentModel(string provider)
    {
        provider = NormalizeGameAgentProvider(provider);
        if (GameAgentProviderModels.TryGetValue(provider, out var saved) && !string.IsNullOrWhiteSpace(saved))
            return saved.Trim();
        if (provider == "lmstudio" && Environment.GetEnvironmentVariable("MTC_GAME_AGENT_LMSTUDIO_MODEL") is { } model &&
            !string.IsNullOrWhiteSpace(model))
            return model;
        return provider switch
        {
            "ollama" => "llama3.1",
            "openai" => "gpt-4o-mini",
            "anthropic" => "claude-sonnet-4-5",
            "openrouter" => "openai/gpt-4o-mini",
            "local" => "local-observer",
            _ => "local-model",
        };
    }

    internal string GetGameAgentApiKey(string provider) => provider switch
    {
        "anthropic" => GameAgentAnthropicApiKey,
        "openai" => GameAgentOpenAiApiKey,
        "openrouter" => GameAgentOpenRouterApiKey,
        _ => string.Empty,
    };

    internal void SetGameAgentApiKey(string provider, string value)
    {
        switch (provider)
        {
            case "anthropic": GameAgentAnthropicApiKey = value; break;
            case "openai": GameAgentOpenAiApiKey = value; break;
            case "openrouter": GameAgentOpenRouterApiKey = value; break;
        }
    }
}
