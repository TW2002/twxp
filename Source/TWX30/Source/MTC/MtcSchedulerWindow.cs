using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace MTC;

internal sealed class MtcSchedulerWindow : Window
{
    private static readonly IBrush BackgroundBrush = Brush.Parse("#080e14");
    private static readonly IBrush Panel = Brush.Parse("#0e212a");
    private static readonly IBrush Edge = Brush.Parse("#397080");
    private static readonly IBrush Text = Brush.Parse("#deeff2");
    private static readonly IBrush Muted = Brush.Parse("#8ec3cd");
    private static readonly IBrush Accent = Brush.Parse("#00d4c9");
    private static readonly IBrush Warning = Brush.Parse("#ffc14a");
    private readonly MtcScheduleStore _store;
    private readonly Func<(IReadOnlyList<MtcScheduleTarget> Targets, MtcScheduleTarget? Selected)> _targets;
    private readonly Func<string> _scriptsDirectory;
    private readonly StackPanel _cards = new() { Spacing = 8 };
    private readonly TextBlock _status = Label("", Warning, 12);
    private IReadOnlyList<MtcScheduledJob>? _shown;
    private bool _editing;

    internal MtcSchedulerWindow(MtcScheduleStore store,
        Func<(IReadOnlyList<MtcScheduleTarget> Targets, MtcScheduleTarget? Selected)> targets, Func<string> scriptsDirectory)
    {
        _store = store;
        _targets = targets;
        _scriptsDirectory = scriptsDirectory;
        Title = "Scheduler";
        Width = 660; Height = 520; MinWidth = 460; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = BackgroundBrush;

        var add = Button("+", primary: true);
        add.Width = 34;
        add.Padding = new Thickness(0);
        add.HorizontalContentAlignment = HorizontalAlignment.Center;
        add.FontSize = 19;
        AutomationProperties.SetName(add, "Add schedule");
        ToolTip.SetTip(add, "Add schedule");
        add.Click += async (_, _) => await AddAsync();
        var header = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(add, Dock.Right);
        header.Children.Add(add);
        header.Children.Add(Label("Scheduled scripts", Text, 17, bold: true));

        var list = new ScrollViewer { Content = _cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(14) };
        grid.Children.Add(header);
        Grid.SetRow(list, 1); grid.Children.Add(list);
        Grid.SetRow(_status, 2); grid.Children.Add(_status);
        Content = grid;
        Opened += async (_, _) => await ReloadAsync();
    }

    internal void ShowError(string message) => _status.Text = message;

    internal bool UsesStore(MtcScheduleStore store) => _store.FilePath == store.FilePath;

    private async Task ReloadAsync()
    {
        try { ShowRows(await _store.ReadAsync()); }
        catch (Exception ex) { ShowError($"Could not read schedules: {ex.Message}"); }
    }

    internal void ShowRows(IReadOnlyList<MtcScheduledJob> rows)
    {
        var ordered = rows.OrderBy(job => job.NextRunUtc is null).ThenBy(job => job.NextRunUtc)
            .ThenByDescending(job => job.LastScheduledUtc).ToArray();
        if (_shown?.SequenceEqual(ordered) == true)
            return;
        _shown = ordered;
        _cards.Children.Clear();
        if (ordered.Length == 0)
        {
            _cards.Children.Add(Label("No scheduled runs", Muted, 13));
            return;
        }
        foreach (var job in ordered)
            _cards.Children.Add(BuildCard(job));
    }

    private Border BuildCard(MtcScheduledJob job)
    {
        var remove = Button("\u00d7");
        remove.Width = 28;
        remove.Padding = new Thickness(0);
        remove.HorizontalContentAlignment = HorizontalAlignment.Center;
        AutomationProperties.SetName(remove, "Remove schedule");
        ToolTip.SetTip(remove, "Remove schedule");
        remove.Click += async (_, _) =>
        {
            remove.IsEnabled = false;
            try
            {
                await _store.RemoveAsync(job.Id);
                ShowError("");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                ShowError($"Could not remove schedule: {ex.Message}");
                remove.IsEnabled = true;
            }
        };

        string name = job.Kind == MtcScheduleKind.Script ? Path.GetFileName(job.Command) : job.Command;
        var title = Label(name, Text, 14, bold: true);
        ToolTip.SetTip(title, job.CommandLine);
        string timing = job.Daily ? $"Daily at {job.Time:t}" : $"Once on {job.Date:d} at {job.Time:t}";
        var info = new StackPanel { Spacing = 3 };
        info.Children.Add(title);
        if (job.Arguments.Length > 0)
            info.Children.Add(Label(job.Arguments, Text, 12));
        info.Children.Add(Label($"{job.Target.Game}  /  {(job.Kind == MtcScheduleKind.Script ? "TWX script" : "Mombot")}  /  {timing}", Muted, 12));
        if (job.WaitingForIdle)
            info.Children.Add(Label("Waiting for the game to be idle", Accent, 12));
        else if (job.NextRunUtc is { } next)
            info.Children.Add(Label($"Next: {next.ToLocalTime():g}", Accent, 12));
        if (job.LastScheduledUtc is { } last)
            info.Children.Add(Label($"{last.ToLocalTime():g}  /  {job.LastResult}",
                job.LastResult.StartsWith("Missed", StringComparison.Ordinal) ||
                job.LastResult.StartsWith("Skipped", StringComparison.Ordinal) ||
                job.LastResult.StartsWith("Failed", StringComparison.Ordinal) ? Warning : Muted, 12));

        var card = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        card.Children.Add(info);
        Grid.SetColumn(remove, 1); card.Children.Add(remove);
        return new Border { Padding = new Thickness(10), CornerRadius = new CornerRadius(6),
            BorderBrush = Edge, BorderThickness = new Thickness(1), Background = Panel, Child = card };
    }

    private async Task AddAsync()
    {
        if (_editing)
            return;
        var (targets, selected) = _targets();
        if (targets.Count == 0)
        {
            ShowError("No configured games are open.");
            return;
        }
        _editing = true;
        try
        {
            var dialog = new ScheduleEditor(targets, selected, _scriptsDirectory());
            if (await dialog.ShowDialog<MtcScheduledJob?>(this) is not { } job)
                return;
            await _store.AddAsync(job);
            ShowError("");
            await ReloadAsync();
        }
        catch (Exception ex) { ShowError($"Could not add schedule: {ex.Message}"); }
        finally { _editing = false; }
    }

    private static TextBlock Label(string text, IBrush color, double size, bool bold = false) => new()
    {
        Text = text, Foreground = color, FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
    };

    private static Button Button(string caption, bool primary = false) => new()
    {
        Content = caption, Background = primary ? Accent : Panel, Foreground = primary ? BackgroundBrush : Text,
        BorderBrush = primary ? Accent : Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
        Padding = new Thickness(10, 4), Height = 32, VerticalAlignment = VerticalAlignment.Top,
    };

    private sealed class ScheduleEditor : Window
    {
        private readonly ComboBox _game;
        private readonly ComboBox _kind = Picker(["Mombot command", "TWX script"]);
        private readonly CalendarDatePicker _date = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly TimePicker _time = new();
        private readonly AutoCompleteBox _command = new() { Watermark = "merch", MinimumPrefixLength = 1 };
        private readonly TextBox _arguments = new() { Watermark = "Optional" };
        private readonly TextBlock _error = Label("", Warning, 12);
        private readonly string _scriptsDirectory;
        private string _script = "";

        internal ScheduleEditor(IReadOnlyList<MtcScheduleTarget> targets, MtcScheduleTarget? selected, string scriptsDirectory)
        {
            _scriptsDirectory = scriptsDirectory;
            Title = "Add schedule";
            Width = 490; SizeToContent = SizeToContent.Height; MinWidth = 390; MaxHeight = 620;
            CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = BackgroundBrush;
            var now = DateTime.Now;
            var initial = now.AddMinutes(5);
            _game = new ComboBox { ItemsSource = targets, SelectedItem = selected ?? targets[0], HorizontalAlignment = HorizontalAlignment.Stretch };
            _date.SelectedDate = initial.Date;
            _time.SelectedTime = new TimeSpan(initial.Hour, initial.Minute, 0);
            var once = new RadioButton { Content = "Once", IsChecked = true, GroupName = "frequency", Foreground = Text };
            var daily = new RadioButton { Content = "Daily", GroupName = "frequency", Foreground = Text };
            var when = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { once, daily } };
            var date = Field("Date", _date);
            var time = Field($"Time ({TimeZoneInfo.Local.Id})", _time);
            var timing = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
            timing.Children.Add(date);
            Grid.SetColumn(time, 1); timing.Children.Add(time);

            var browse = Button("Browse...");
            var scriptName = Label("No script selected", Muted, 12);
            var filePicker = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            filePicker.Children.Add(scriptName);
            Grid.SetColumn(browse, 1); filePicker.Children.Add(browse);
            var command = Field("Command", _command);
            var script = Field("Script", filePicker);
            var arguments = Field("Arguments", _arguments);
            void UpdateFields()
            {
                bool twx = _kind.SelectedIndex == 1;
                command.IsVisible = !twx;
                script.IsVisible = twx;
                date.IsVisible = daily.IsChecked != true;
                Grid.SetColumn(time, daily.IsChecked == true ? 0 : 1);
                time.HorizontalAlignment = HorizontalAlignment.Left;
                arguments.IsVisible = twx ? _script.Length != 0 : !string.IsNullOrWhiteSpace(_command.Text);
                _arguments.Watermark = twx ? "Optional" : "50000 o e neg skipcim";
                ToolTip.SetTip(_arguments, twx ? "Scripts receive $ARGS, $ARGC and $ARG1, $ARG2, ..." : null);
            }
            browse.Click += async (_, _) =>
            {
                if (await PickScriptAsync() is not { } path)
                    return;
                _script = path;
                scriptName.Text = Path.GetFileName(path);
                ToolTip.SetTip(scriptName, path);
                _error.Text = "";
                UpdateFields();
            };
            daily.IsCheckedChanged += (_, _) => UpdateFields();
            _kind.SelectionChanged += (_, _) => UpdateFields();
            _command.PropertyChanged += (_, e) =>
            {
                if (e.Property == AutoCompleteBox.TextProperty)
                    UpdateFields();
            };
            UpdateFields();

            var cancel = Button("Cancel");
            cancel.Click += (_, _) => Close(null);
            var save = Button("Add schedule", primary: true);
            save.Click += (_, _) => Save(daily.IsChecked == true);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, save } };
            Content = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = new StackPanel { Spacing = 10, Margin = new Thickness(15), Children =
                    { Field("Game", _game), when, timing, Field("Run", _kind), command, script, arguments, _error, buttons } } };
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(null); };
            Opened += async (_, _) => await LoadCommandsAsync();
        }

        private static ComboBox Picker(string[] values) => new()
        {
            ItemsSource = values, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        private static StackPanel Field(string name, Control input)
        {
            AutomationProperties.SetName(input, name);
            return new StackPanel { Spacing = 4, Children = { Label(name, Muted, 12), input } };
        }

        private async Task LoadCommandsAsync()
        {
            string[] initial = mombot.mombotCatalog.InitialCommands.Select(spec => spec.Name)
                .Concat(mombot.mombotCatalog.AllInternalCommands).ToArray();
            _command.ItemsSource = initial;
            try
            {
                _command.ItemsSource = await Task.Run(() => initial.Concat(GameAgentWorkspace.DiscoverCommandNames(Path.Combine(_scriptsDirectory, "mombot")))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        private async Task<string?> PickScriptAsync()
        {
            try
            {
                using var folder = await StorageProvider.TryGetFolderFromPathAsync(_scriptsDirectory);
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Choose TWX Script", SuggestedStartLocation = folder, AllowMultiple = false,
                    FileTypeFilter = [new FilePickerFileType("TWX scripts") { Patterns = ["*.ts", "*.cts"] }],
                });
                if (files.Count == 0)
                    return null;
                using var file = files[0];
                string? path = file.TryGetLocalPath();
                if (path != null && MtcScheduleTiming.IsTwxScriptPath(path) && File.Exists(path))
                    return path;
                _error.Text = "Choose a local .ts or .cts script.";
            }
            catch (Exception ex) { _error.Text = $"Could not choose a script: {ex.Message}"; }
            return null;
        }

        private void Save(bool daily)
        {
            if (_game.SelectedItem is not MtcScheduleTarget game || _time.SelectedTime is not { } pickedTime ||
                (!daily && _date.SelectedDate is null))
            {
                _error.Text = "Choose a game, date, and time.";
                return;
            }
            var kind = _kind.SelectedIndex == 1 ? MtcScheduleKind.Script : MtcScheduleKind.Mombot;
            string command = kind == MtcScheduleKind.Script ? _script : (_command.Text ?? "").Trim();
            if (kind == MtcScheduleKind.Script ? !MtcScheduleTiming.IsTwxScriptPath(command) || !File.Exists(command) : !MtcScheduleTiming.IsMombotCommand(command))
            {
                _error.Text = kind == MtcScheduleKind.Script ? "Choose a .ts or .cts script." : "Enter one command name, such as merch.";
                return;
            }
            string arguments = (_arguments.Text ?? "").Trim();
            if (!MtcScheduleTiming.ValidArguments(kind, arguments))
            {
                _error.Text = "Enter arguments for a single run on one line.";
                return;
            }
            var date = DateOnly.FromDateTime(_date.SelectedDate ?? DateTime.Today);
            var time = TimeOnly.FromTimeSpan(pickedTime);
            var now = DateTimeOffset.UtcNow;
            var next = daily ? MtcScheduleTiming.NextDaily(now, time, TimeZoneInfo.Local)
                : MtcScheduleTiming.Occurrence(date, time, TimeZoneInfo.Local);
            if (next <= now)
            {
                _error.Text = "Choose a time in the future.";
                return;
            }
            Close(new MtcScheduledJob(Guid.NewGuid(), game, kind, command, arguments, daily, date, time, next));
        }
    }
}
