using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using TWXProxy.Core;

namespace MTC;

// Each console owns its terminal; changing the inspector never rebinds this view.
internal sealed class CommandDeckConsole : Border
{
    private static readonly IBrush RecordIdle = Brush.Parse("#e04c4c");
    private static readonly IBrush RecordActive = Brush.Parse("#ff3636");
    private static readonly IBrush StopActive = Brush.Parse("#ffd678");
    private static readonly IBrush PlayActive = Brush.Parse("#60e18a");
    private static readonly IBrush AlertEdge = Brush.Parse("#e83845");
    private readonly TextBlock _title;
    private readonly Border _bustIndicator;
    private readonly TextBlock _status;
    private readonly TextBlock _input;
    private readonly TextBlock _starDock;
    private readonly TextBlock _backdoor;
    private readonly TextBlock _rylos;
    private readonly TextBlock _alpha;
    private readonly TextBlock _botMode;
    private readonly TextBlock _explored;
    private readonly Border _gameTimeZoneBadge;
    private readonly TextBlock _gameTimeZoneLabel;
    private readonly Button _comms;
    private readonly CommandDeckCommPanel _commPanel;
    private readonly RowDefinition _commSplitterRow;
    private readonly RowDefinition _commPanelRow;
    private readonly Button _expand;
    private readonly Button _record;
    private readonly Button _stop;
    private readonly Button _play;
    private readonly Border _terminalHost;
    private readonly TerminalControl _terminal;
    private readonly IBrush _edge;
    private readonly IBrush _accent;
    private readonly IBrush _text;
    private bool _active;
    private bool _redAlert;
    private bool _dragSource;
    private bool _dropTarget;
    private bool _commVisible;
    private double _commHeight = 150;
    private ModDatabase? _explorationDatabase;
    private long _explorationStamp = -1;
    private long _explorationNextRefresh;
    private bool _explorationRunning;
    private bool _attached;

    public CommandDeckConsole(TerminalControl terminal, Action select, Action expand,
        Action close, Action record, Action stop, Action play, Action toggleComms,
        Action<Button> openProxyMenu, CommandDeckCommPanel commPanel, ScriptWindowPalette palette)
    {
        _terminal = terminal;
        _commPanel = commPanel;
        _edge = palette.Edge; _accent = palette.Accent; _text = palette.Text;
        BorderBrush = _edge; BorderThickness = new Thickness(2);
        CornerRadius = new CornerRadius(4); Background = palette.Frame; ClipToBounds = true;
        _title = new TextBlock { FontSize = 13, FontWeight = FontWeight.Bold,
            Foreground = palette.Text, TextTrimming = TextTrimming.CharacterEllipsis };
        _bustIndicator = MainWindow.BuildSectorBustIndicator();
        _status = new TextBlock { FontSize = 10, Foreground = palette.Text,
            TextTrimming = TextTrimming.CharacterEllipsis };
        var statusContent = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        statusContent.Children.Add(_bustIndicator);
        Grid.SetColumn(_status, 1); statusContent.Children.Add(_status);
        _input = new TextBlock { Text = "INPUT", FontSize = 10, FontWeight = FontWeight.Bold,
            Foreground = palette.Accent, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        var dragHandle = new Border
        {
            Background = Brushes.Transparent, Padding = new Thickness(10, 6),
            Child = _title, Cursor = new Cursor(StandardCursorType.SizeAll), Focusable = true,
        };
        ToolTip.SetTip(dragHandle, "Drag to move console");
        Avalonia.Automation.AutomationProperties.SetName(dragHandle, "Move or select console");
        dragHandle.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space)) return;
            select();
            e.Handled = true;
        };
        DragHandle = dragHandle;
        _expand = ActionButton("\u25a1", "Expand console", expand, palette);
        _record = ActionButton("\u25cf", "Record Quick Macro", record, palette);
        _stop = ActionButton("\u25a0", "Stop Recording", stop, palette);
        _play = ActionButton("\u25b6", "Open Quick Macro Player", play, palette);
        Button? proxyButton = null;
        proxyButton = ActionButton(BuildRemoteControlIcon(palette), "JSON-RPC", () => openProxyMenu(proxyButton!), palette);
        proxyButton.Focusable = false;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5,
            Margin = new Thickness(4), Children = { _input, proxyButton, _record, _stop, _play, _expand,
                ActionButton("\u00d7", "Close game", close, palette) } };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Background = palette.Header };
        header.Children.Add(dragHandle); Grid.SetColumn(actions, 1); header.Children.Add(actions);
        var statusButton = new Button { Content = statusContent, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 0, 8, 6) };
        statusButton.Click += (_, _) => select();
        Grid.SetRow(statusButton, 1); Grid.SetColumnSpan(statusButton, 2); header.Children.Add(statusButton);
        _terminalHost = new Border { Background = Brushes.Black, Padding = new Thickness(5), Child = terminal };
        var scaler = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            Child = _terminalHost };
        var reminders = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        TextBlock Reminder(string name, string color)
        {
            var text = new TextBlock { FontSize = 10, Foreground = palette.Text };
            ToolTip.SetTip(text, name);
            reminders.Children.Add(new Border { Child = text, BorderBrush = Brush.Parse(color),
                BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(3, 1), Margin = new Thickness(0, 1, 5, 1) });
            return text;
        }
        _starDock = Reminder("StarDock", "#dcb347");
        _backdoor = Reminder("StarDock backdoor", "#f0596c");
        _rylos = Reminder("Rylos", "#00c9bd");
        _alpha = Reminder("Alpha Centauri", "#80b4ff");
        _botMode = new TextBlock { FontSize = 10, Foreground = palette.Text, Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis };
        reminders.Children.Add(_botMode);
        _explored = new TextBlock { FontSize = 10, Foreground = palette.Text, Text = "--% Explored",
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(6, 0, 0, 0) };
        _gameTimeZoneLabel = new TextBlock { FontSize = 10, FontWeight = FontWeight.Bold, Foreground = palette.Text };
        _gameTimeZoneBadge = new Border { Child = _gameTimeZoneLabel, Background = palette.Header,
            BorderBrush = palette.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
            Padding = new Thickness(4, 2), Margin = new Thickness(2, 0),
            VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        ToolTip.SetTip(_gameTimeZoneBadge, "Game time relative to this computer at connection");
        _comms = new Button { Content = "COMMS", FontSize = 10, FontWeight = FontWeight.Bold,
            Padding = new Thickness(5, 2), Margin = new Thickness(4, 0, 4, 0),
            Background = Brushes.Transparent, Foreground = palette.Text, BorderBrush = palette.Edge,
            VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_comms, "Toggle this game's comm window");
        _comms.Click += (_, _) => toggleComms();
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), MinHeight = 40, Margin = new Thickness(6, 0), ClipToBounds = true };
        footer.Children.Add(reminders);
        Grid.SetColumn(_gameTimeZoneBadge, 1); footer.Children.Add(_gameTimeZoneBadge);
        Grid.SetColumn(_comms, 2); footer.Children.Add(_comms);
        Grid.SetColumn(_explored, 3); footer.Children.Add(_explored);
        footer.SizeChanged += (_, _) => _botMode.MaxWidth = Math.Max(0, footer.Bounds.Width - _gameTimeZoneBadge.Bounds.Width - _comms.Bounds.Width - _explored.Bounds.Width - 6);
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*,0,0,Auto") };
        _commSplitterRow = body.RowDefinitions[2];
        _commPanelRow = body.RowDefinitions[3];
        body.Children.Add(header);
        var terminalArea = new Border { Background = Brushes.Black, Child = scaler, ClipToBounds = true };
        Grid.SetRow(terminalArea, 1); body.Children.Add(terminalArea);
        var splitter = new GridSplitter { Height = 5, Background = palette.Edge,
            ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ShowsPreview = true };
        Grid.SetRow(splitter, 2); body.Children.Add(splitter);
        Grid.SetRow(commPanel, 3); body.Children.Add(commPanel);
        Grid.SetRow(footer, 4); body.Children.Add(footer); Child = body;
        splitter.IsVisible = false;
        _commPanel.IsVisible = false;
        _commSplitter = splitter;
        terminalArea.SizeChanged += (_, _) => FitTerminal(terminal, terminalArea.Bounds.Size);
        AttachedToVisualTree += (_, _) => _attached = true;
        DetachedFromVisualTree += (_, _) => { _attached = false; _explorationDatabase = null; };
        FitTerminal(terminal, default);
    }

    private readonly GridSplitter _commSplitter;

    public Control DragHandle { get; }

    public void SetDragFeedback(bool source, bool target)
    {
        _dragSource = source;
        _dropTarget = target;
        ApplyFrameFeedback();
    }

    private void ApplyFrameFeedback()
    {
        Opacity = _dragSource ? 0.62 : 1;
        BorderThickness = new Thickness(_dropTarget ? 4 : 2);
        BorderBrush = _redAlert ? AlertEdge : _dropTarget || _active ? _accent : _edge;
    }

    public void SetCommVisible(bool visible)
    {
        if (_commVisible == visible) return;
        if (_commVisible && _commPanel.Bounds.Height >= 90)
            _commHeight = _commPanel.Bounds.Height;
        _commVisible = visible;
        _terminal.PreserveScrollbackOnHeightResize = visible;
        _commSplitterRow.Height = new GridLength(visible ? 5 : 0);
        _commPanelRow.Height = new GridLength(visible ? _commHeight : 0);
        _commSplitter.IsVisible = visible;
        _commPanel.IsVisible = visible;
        _comms.Background = visible ? _accent : Brushes.Transparent;
        _comms.Foreground = visible ? Brushes.Black : _text;
        if (visible) _commPanel.Refresh();
    }

    public void FocusCommComposer() => _commPanel.FocusComposer();

    public void RefreshComm(CommMessageChannel? channel = null)
    {
        if (!_commPanel.IsVisible) return;
        if (channel.HasValue) _commPanel.RefreshIfSelected(channel.Value);
        else _commPanel.Refresh();
    }

    private void FitTerminal(TerminalControl terminal, Size available)
    {
        double width = terminal.MinimumPixelWidth + 10;
        double factor = available.Width > 0 ? Math.Min(1, available.Width / width) : 1;
        _terminalHost.Width = Math.Max(width, available.Width / Math.Max(.1, factor));
        _terminalHost.Height = available.Height > 0
            ? available.Height / Math.Max(.1, factor)
            : terminal.MinimumPixelHeight + 10;
    }

    public void Update(string title, string status, string starDock, string backdoor, string rylos, string alpha,
        string mode, string gameTimeZone, bool connected, bool recording, bool active, bool expanded, bool busted, bool redAlert)
    {
        _title.Text = title; ToolTip.SetTip(_title, title);
        _bustIndicator.IsVisible = busted;
        _status.Text = status; ToolTip.SetTip(_status, status); _input.IsVisible = active;
        _starDock.Text = "SD " + starDock; _backdoor.Text = "BD " + backdoor;
        _rylos.Text = "Rylos " + rylos; _alpha.Text = "Alpha " + alpha;
        _botMode.Text = "Bot Mode: " + mode; ToolTip.SetTip(_botMode, _botMode.Text);
        _gameTimeZoneLabel.Text = gameTimeZone;
        _gameTimeZoneBadge.IsVisible = !string.IsNullOrEmpty(gameTimeZone);
        _record.IsEnabled = connected && !recording;
        _stop.IsEnabled = recording;
        _play.IsEnabled = !recording;
        _record.Foreground = recording ? RecordActive : RecordIdle;
        _stop.Foreground = _stop.IsEnabled ? StopActive : _edge;
        _play.Foreground = _play.IsEnabled ? PlayActive : _edge;
        _active = active; _redAlert = redAlert;
        ApplyFrameFeedback();
        _expand.Content = expanded ? "\u25a3" : "\u25a1";
        ToolTip.SetTip(_expand, expanded ? "Restore tiled consoles" : "Expand console");
    }

    public async void RefreshExploration(ModDatabase? database)
    {
        if (!ReferenceEquals(database, _explorationDatabase))
        {
            _explorationDatabase = database; _explorationStamp = -1; _explorationNextRefresh = 0;
            _explored.Text = "--% Explored";
        }
        if (database is not { IsOpen: true } || database.DBHeader.Sectors <= 0)
        { _explored.Text = "--% Explored"; _explorationStamp = -1; return; }
        if (!_attached || !IsVisible || _explorationRunning || _explorationStamp == database.ChangeStamp ||
            Environment.TickCount64 < _explorationNextRefresh) return;
        _explorationRunning = true; _explorationNextRefresh = Environment.TickCount64 + 2000;
        long stamp = database.ChangeStamp;
        try
        {
            // Never count sectors on the UI thread or reuse another console's database.
            var summary = await Task.Run(() => SectorExplorationSummary.Read(database));
            if (!_attached || !ReferenceEquals(database, _explorationDatabase) || !database.IsOpen || database.ChangeStamp != stamp) return;
            _explorationStamp = stamp;
            _explored.Text = summary.Total > 0 ? summary.Text : "--% Explored";
        }
        catch (Exception ex) { GlobalModules.DebugLog($"[MTC] Deck exploration summary failed: {ex.Message}\n"); }
        finally { _explorationRunning = false; }
    }

    private static Control BuildRemoteControlIcon(ScriptWindowPalette palette) => new Canvas
    {
        Width = 20,
        Height = 16,
        IsHitTestVisible = false,
        Children =
        {
            new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M 5,3.5 V 3 Q 5,1.5 6.5,1.5 H 17 Q 18.5,1.5 18.5,3 V 10 Q 18.5,11.5 17,11.5 H 6.5 Q 5,11.5 5,10 V 9.5 M 11.75,11.5 V 14.5 M 8.5,14.5 H 15"),
                Stroke = palette.Text,
                StrokeThickness = 1.25,
            },
            new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M 1.5,6.5 H 12 M 9.25,3.75 L 12,6.5 L 9.25,9.25"),
                Stroke = palette.Accent,
                StrokeThickness = 1.5,
            },
        },
    };

    internal static Button ActionButton(object content, string name, Action action, ScriptWindowPalette palette)
    {
        var button = new Button { Content = content, Width = 26, Height = 26, Padding = new Thickness(0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = palette.Text,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(button, name);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    internal static Button AssistantButton(Action action, ScriptWindowPalette palette)
    {
        var button = ActionButton("AI", "MTC Assistant for this game", action, palette);
        button.Width = 31;
        button.Height = 23;
        button.FontSize = 11;
        button.FontWeight = FontWeight.Bold;
        button.Foreground = palette.Accent;
        button.Background = palette.Header;
        button.BorderBrush = palette.Edge;
        button.BorderThickness = new Thickness(1);
        return button;
    }
}
