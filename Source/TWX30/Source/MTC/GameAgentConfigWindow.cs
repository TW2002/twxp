using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace MTC;

internal sealed class GameAgentConfigWindow : Window
{
    private static readonly IBrush BgWindow = new SolidColorBrush(Color.FromRgb(5, 24, 30));
    private static readonly IBrush BgPanel = new SolidColorBrush(Color.FromRgb(8, 45, 56));
    private static readonly IBrush BgInput = new SolidColorBrush(Color.FromRgb(4, 22, 28));
    private static readonly IBrush BdInput = new SolidColorBrush(Color.FromRgb(9, 126, 149));
    private static readonly IBrush FgNormal = new SolidColorBrush(Color.FromRgb(230, 243, 246));
    private static readonly IBrush FgMuted = new SolidColorBrush(Color.FromRgb(150, 198, 209));
    private static readonly IBrush FgLabel = new SolidColorBrush(Color.FromRgb(0, 239, 239));
    private static readonly IBrush BgButton = new SolidColorBrush(Color.FromRgb(10, 93, 109));
    private static readonly IBrush BgButtonSoft = new SolidColorBrush(Color.FromRgb(9, 63, 76));
    private static readonly IBrush AccentBorder = new SolidColorBrush(Color.FromRgb(18, 214, 214));

    private readonly AppPreferences _preferences;
    private readonly AppPreferences _draft;
    private readonly ComboBox _providerCombo;
    private readonly TextBox _connectionBox;
    private readonly TextBox _twxdbPortBox;
    private readonly ComboBox _modelCombo;
    private readonly ComboBox _contextCombo;
    private readonly ComboBox _computeCombo;
    private readonly ComboBox _automationCombo;
    private readonly TextBlock _connectionLabel;
    private readonly TextBlock _statusText;
    private GameAgentProviderChoice? _loadedProvider;
    private int _modelRefreshRevision;
    private static readonly ComputeChoice[] ComputeChoices =
    [
        new(AppPreferences.GameAgentComputeAuto, "Auto (default)"),
        new(AppPreferences.GameAgentComputeCpu, "CPU only"),
    ];

    public GameAgentConfigWindow(AppPreferences preferences, Control? gameDetails = null)
    {
        _preferences = preferences;
        _draft = preferences.CreateGameAgentDraft();

        Title = gameDetails == null ? "Configure MTC Assistant (All Games)" : "MTC Assistant Settings";
        Width = gameDetails == null ? 620 : 650;
        Height = gameDetails == null ? 485 : 650;
        MinWidth = 560;
        MinHeight = 340;
        Background = BgWindow;
        FontFamily = new FontFamily("Cascadia Code, Menlo, Consolas, Courier New, monospace");

        _providerCombo = BuildCombo(220);
        _providerCombo.ItemsSource = GameAgentProviders.Choices;
        _providerCombo.SelectedItem = GameAgentProviders.Find(_draft.GameAgentProvider);
        _providerCombo.SelectionChanged += (_, _) => _ = OnProviderChangedAsync();

        _connectionBox = BuildTextBox();
        _connectionLabel = BuildLabel("Port");
        _twxdbPortBox = BuildTextBox();
        _twxdbPortBox.Text = _draft.GameAgentTwxdbPort.ToString();
        _automationCombo = BuildCombo(220);
        _automationCombo.ItemsSource = new[] { "Ask (approve commands)", "Full automation" };
        _automationCombo.SelectedIndex = _draft.GameAgentFullAutomation ? 1 : 0;
        Avalonia.Automation.AutomationProperties.SetName(_automationCombo, "Automation mode");
        ToolTip.SetTip(_automationCombo, "Full automation can submit one validated Mombot command for an explicit action request without another click.");

        _modelCombo = BuildCombo(320);

        _contextCombo = BuildCombo(160);
        _contextCombo.ItemsSource = BuildContextLimitChoices();
        _contextCombo.SelectedItem = FindContextLimitChoice(_draft.GameAgentContextLimitCharacters);
        _computeCombo = BuildCombo(185);
        _computeCombo.ItemsSource = ComputeChoices;
        _computeCombo.SelectedItem = ComputeChoices.First(choice => choice.Id == _draft.GameAgentCompute);
        Avalonia.Automation.AutomationProperties.SetName(_computeCombo, "Bundled inference");

        var refreshButton = BuildActionButton("Refresh", primary: false);
        refreshButton.Click += async (_, _) => await RefreshModelsAsync();

        _statusText = new TextBlock
        {
            Foreground = FgMuted,
            TextWrapping = TextWrapping.Wrap,
        };

        var saveButton = BuildActionButton("Save", primary: true);
        Closing += (_, e) => e.Cancel = !saveButton.IsEnabled;
        saveButton.Click += async (_, _) =>
        {
            saveButton.IsEnabled = false;
            try
            {
                await SaveToPreferencesAsync();
                saveButton.IsEnabled = true;
                Close(true);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _statusText.Text = $"Could not save shared Assistant settings: {ex.Message}";
                saveButton.IsEnabled = true;
            }
        };

        var cancelButton = BuildActionButton("Cancel", primary: false);
        cancelButton.Click += (_, _) => Close(false);

        var form = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("155,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 12,
            RowSpacing = 12,
        };

        form.Children.Add(BuildLabel("Provider").WithColumn(0).WithRow(0));
        form.Children.Add(_providerCombo.WithColumn(1).WithRow(0));
        form.Children.Add(_connectionLabel.WithColumn(0).WithRow(1));
        form.Children.Add(_connectionBox.WithColumn(1).WithRow(1));
        form.Children.Add(BuildLabel("Model").WithColumn(0).WithRow(2));
        form.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,16,120"),
            Children =
            {
                _modelCombo.WithColumn(0),
                refreshButton.WithColumn(2),
            },
        }.WithColumn(1).WithRow(2));
        form.Children.Add(BuildLabel("Max Context").WithColumn(0).WithRow(3));
        form.Children.Add(_contextCombo.WithColumn(1).WithRow(3));
        form.Children.Add(BuildLabel("TWXDB Port").WithColumn(0).WithRow(4));
        form.Children.Add(_twxdbPortBox.WithColumn(1).WithRow(4));
        form.Children.Add(BuildLabel("Bundled inference").WithColumn(0).WithRow(5));
        form.Children.Add(_computeCombo.WithColumn(1).WithRow(5));
        form.Children.Add(BuildLabel("Automation").WithColumn(0).WithRow(6));
        form.Children.Add(_automationCombo.WithColumn(1).WithRow(6));
        form.Children.Add(_statusText.WithColumn(0).WithRow(7));
        Grid.SetColumnSpan(_statusText, 2);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancelButton, saveButton },
        };

        var settings = new StackPanel { Spacing = 16, Children = { form } };
        if (gameDetails != null) settings.Children.Add(gameDetails);
        buttons.Margin = new Thickness(0, 12, 0, 0);
        var layout = new DockPanel
        {
            Children = { buttons.WithDock(Dock.Bottom), new ScrollViewer { Content = settings } },
        };
        Content = new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(18),
            Background = BgPanel,
            BorderBrush = AccentBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Child = layout,
        };

        LoadProviderValues();
        Opened += async (_, _) => await RefreshModelsOnOpenAsync();
    }

    private async System.Threading.Tasks.Task OnProviderChangedAsync()
    {
        _modelRefreshRevision++;
        if (_loadedProvider is { } previous)
            CaptureProvider(previous);
        LoadProviderValues();
        GameAgentProviderChoice provider = GetSelectedProvider();
        if (provider.UsesApiKey)
            return;

        await RefreshModelsAsync();
    }

    private async System.Threading.Tasks.Task RefreshModelsOnOpenAsync()
    {
        GameAgentProviderChoice provider = GetSelectedProvider();
        if (provider.UsesApiKey)
            return;

        await RefreshModelsAsync();
    }

    private void LoadProviderValues()
    {
        GameAgentProviderChoice provider = GetSelectedProvider();
        _loadedProvider = provider;
        _connectionLabel.Text = provider.UsesApiKey ? "API Key" : "Port";
        _connectionLabel.IsVisible = provider.UsesPort || provider.UsesApiKey;
        _connectionBox.IsVisible = provider.UsesPort || provider.UsesApiKey;
        _connectionBox.PasswordChar = provider.UsesApiKey ? '*' : '\0';

        _connectionBox.Text = provider.Id switch
        {
            "ollama" => AppPreferences.NormalizeGameAgentPort(_draft.GameAgentOllamaPort, provider.DefaultPort).ToString(),
            "lmstudio" => AppPreferences.NormalizeGameAgentPort(_draft.GameAgentLmStudioPort, provider.DefaultPort).ToString(),
            _ => _draft.GetGameAgentApiKey(provider.Id),
        };

        string saved = ResolveProviderModel(provider.Id);
        _modelCombo.ItemsSource = string.IsNullOrWhiteSpace(saved) ? [] : new[] { saved };
        _modelCombo.SelectedIndex = string.IsNullOrWhiteSpace(saved) ? -1 : 0;
        _modelCombo.IsEnabled = provider.Id != "local";
        _statusText.Text = provider.UsesApiKey && string.IsNullOrWhiteSpace(_connectionBox.Text)
            ? $"Enter a {provider.Label} API key, then click Refresh to load models."
            : string.Empty;
    }

    private async System.Threading.Tasks.Task RefreshModelsAsync()
    {
        GameAgentProviderChoice provider = GetSelectedProvider();
        if (provider.Id == "local")
            return;
        if (provider.UsesApiKey && string.IsNullOrWhiteSpace(_connectionBox.Text))
        {
            _statusText.Text = $"Enter a {provider.Label} API key before refreshing models.";
            return;
        }

        string selected = _modelCombo.SelectedItem?.ToString() ?? ResolveProviderModel(provider.Id);
        int revision = ++_modelRefreshRevision;
        try
        {
            _statusText.Text = $"Loading {provider.Label} models...";
            IReadOnlyList<string> models = await GameAgentProviders.GetAvailableModelsAsync(BuildProviderConfig(provider), CancellationToken.None);
            if (revision != _modelRefreshRevision) return;
            if (models.Count == 0)
            {
                _statusText.Text = $"{provider.Label} returned no models.";
                return;
            }

            _modelCombo.ItemsSource = models;
            _modelCombo.SelectedItem = models.Contains(selected, StringComparer.OrdinalIgnoreCase)
                ? models.First(model => string.Equals(model, selected, StringComparison.OrdinalIgnoreCase))
                : models[0];
            _statusText.Text = $"Loaded {models.Count} {provider.Label} model(s).";
        }
        catch (Exception ex)
        {
            if (revision != _modelRefreshRevision) return;
            _statusText.Text = $"{provider.Label} model list unavailable: {ex.Message}";
        }
    }

    private async System.Threading.Tasks.Task SaveToPreferencesAsync()
    {
        GameAgentProviderChoice provider = GetSelectedProvider();
        CaptureProvider(provider);
        _draft.GameAgentProvider = provider.Id;
        _draft.GameAgentFullAutomation = _automationCombo.SelectedIndex == 1;
        _draft.GameAgentTwxdbPort = int.TryParse(_twxdbPortBox.Text, out int twxdbPort)
            ? AppPreferences.NormalizeGameAgentPort(twxdbPort, TwxdbAssistantService.DefaultPort)
            : TwxdbAssistantService.DefaultPort;
        _draft.GameAgentCompute = (_computeCombo.SelectedItem as ComputeChoice)?.Id ?? AppPreferences.GameAgentComputeAuto;
        _draft.GameAgentContextLimitCharacters = _contextCombo.SelectedItem is ContextLimitChoice context
            ? context.Characters : 16384;
        await TwxdbAssistantService.SaveSharedSettingsAsync(_preferences, _draft);
    }

    private void CaptureProvider(GameAgentProviderChoice provider)
    {
        if (provider.Id == "lmstudio")
            _draft.GameAgentLmStudioPort = ReadPort(provider.DefaultPort);
        if (provider.Id == "ollama")
            _draft.GameAgentOllamaPort = ReadPort(provider.DefaultPort);
        if (provider.UsesApiKey)
            _draft.SetGameAgentApiKey(provider.Id, _connectionBox.Text?.Trim() ?? string.Empty);
        string model = _modelCombo.SelectedItem?.ToString()?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(model))
            _draft.GameAgentProviderModels[provider.Id] = model;
    }

    private GameAgentProviderConfig BuildProviderConfig(GameAgentProviderChoice provider)
        => new()
        {
            Provider = provider.Id,
            Model = _modelCombo.SelectedItem?.ToString() ?? ResolveProviderModel(provider.Id),
            Port = ReadPort(provider.DefaultPort),
            ApiKey = provider.UsesApiKey ? _connectionBox.Text?.Trim() ?? string.Empty : string.Empty,
        };

    private GameAgentProviderChoice GetSelectedProvider()
        => _providerCombo.SelectedItem as GameAgentProviderChoice ?? GameAgentProviders.Choices[0];

    private int ReadPort(int fallback)
        => int.TryParse(_connectionBox.Text, out int port)
            ? AppPreferences.NormalizeGameAgentPort(port, fallback)
            : fallback;

    private string ResolveProviderModel(string provider) => _draft.ResolveGameAgentModel(provider);

    private static IReadOnlyList<ContextLimitChoice> BuildContextLimitChoices()
    {
        var choices = new List<ContextLimitChoice>();
        for (int value = 16384; value <= 262144; value += 16384)
            choices.Add(new ContextLimitChoice(value));
        return choices;
    }

    private static ContextLimitChoice FindContextLimitChoice(int characters)
        => new(AppPreferences.NormalizeGameAgentContextLimit(characters));

    private sealed record ComputeChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private static TextBlock BuildLabel(string text)
        => new()
        {
            Text = text,
            Foreground = FgLabel,
            VerticalAlignment = VerticalAlignment.Center,
        };

    private static TextBox BuildTextBox()
        => new()
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = BgInput,
            Foreground = FgNormal,
            BorderBrush = BdInput,
            Padding = new Thickness(6),
            CaretBrush = FgLabel,
        };

    private static ComboBox BuildCombo(double width)
        => new()
        {
            MinWidth = width,
            MaxWidth = width == 320 ? 560 : double.PositiveInfinity,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = BgInput,
            Foreground = FgNormal,
            BorderBrush = BdInput,
            Padding = new Thickness(6),
        };

    private static Button BuildActionButton(string text, bool primary)
        => new()
        {
            Content = text,
            MinWidth = 110,
            Height = 34,
            Background = primary ? BgButton : BgButtonSoft,
            BorderBrush = primary ? AccentBorder : BdInput,
            Foreground = FgNormal,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 4),
        };

    private sealed class ContextLimitChoice
    {
        public ContextLimitChoice(int characters)
        {
            Characters = characters;
        }

        public int Characters { get; }

        public override string ToString()
            => $"{Characters / 1024} KB";

        public override bool Equals(object? obj)
            => obj is ContextLimitChoice other && Characters == other.Characters;

        public override int GetHashCode()
            => Characters;
    }
}
