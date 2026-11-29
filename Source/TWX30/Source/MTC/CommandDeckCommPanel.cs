using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using TWXProxy.Core;

namespace MTC;

internal sealed class CommandDeckCommPanel : Border
{
    private readonly Func<CommMessageChannel> _selectedChannel;
    private readonly Action<CommMessageChannel> _selectChannel;
    private readonly Func<string> _privateTarget;
    private readonly Action<string> _setPrivateTarget;
    private readonly Action<SelectableTextBlock, ScrollViewer, CommMessageChannel> _renderLog;
    private readonly Func<CommMessageChannel, string, string, Task<bool>> _send;
    private readonly IBrush _accent;
    private readonly Dictionary<CommMessageChannel, Button> _tabs = new();
    private readonly SelectableTextBlock _log;
    private readonly ScrollViewer _viewer;
    private readonly Grid _composer;
    private readonly TextBox _target;
    private readonly TextBox _message;

    public CommandDeckCommPanel(
        Func<CommMessageChannel> selectedChannel,
        Action<CommMessageChannel> selectChannel,
        Func<string> privateTarget,
        Action<string> setPrivateTarget,
        Action<SelectableTextBlock, ScrollViewer, CommMessageChannel> renderLog,
        Func<CommMessageChannel, string, string, Task<bool>> send,
        ScriptWindowPalette palette)
    {
        _selectedChannel = selectedChannel;
        _selectChannel = selectChannel;
        _privateTarget = privateTarget;
        _setPrivateTarget = setPrivateTarget;
        _renderLog = renderLog;
        _send = send;
        _accent = palette.Accent;

        Background = palette.Frame;
        BorderBrush = palette.Edge;
        BorderThickness = new Thickness(1, 0, 1, 1);
        MinHeight = 90;
        ClipToBounds = true;

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7,
            Margin = new Thickness(6, 2) };
        AddTab(tabs, "FedComm", CommMessageChannel.FedComm, palette);
        AddTab(tabs, "Subspace", CommMessageChannel.Subspace, palette);
        AddTab(tabs, "Private", CommMessageChannel.Private, palette);
        AddTab(tabs, "Events", CommMessageChannel.Event, palette);

        _log = new SelectableTextBlock { Foreground = Brushes.White, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Code, Menlo, Consolas, Courier New, monospace"),
            FontSize = 11, Margin = new Thickness(6, 0, 6, 3) };
        CommLogClipboard.Attach(_log);
        _viewer = new ScrollViewer { Content = _log, Background = Brushes.Black,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        _target = new TextBox { Width = 105, Watermark = "User", FontSize = 11 };
        _target.LostFocus += (_, _) => _setPrivateTarget(_target.Text ?? string.Empty);
        _message = new TextBox { Watermark = "Enter message", FontSize = 11 };
        _message.KeyDown += async (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter) return;
            e.Handled = true;
            await SendAsync();
        };
        var sendButton = new Button { Content = "Send", MinWidth = 48, Padding = new Thickness(6, 2) };
        sendButton.Click += async (_, _) => await SendAsync();
        _composer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(5, 2, 5, 5), ColumnSpacing = 5 };
        _composer.Children.Add(_target);
        Grid.SetColumn(_message, 1); _composer.Children.Add(_message);
        Grid.SetColumn(sendButton, 2); _composer.Children.Add(sendButton);

        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), ClipToBounds = true };
        body.Children.Add(tabs);
        Grid.SetRow(_viewer, 1); body.Children.Add(_viewer);
        Grid.SetRow(_composer, 2); body.Children.Add(_composer);
        Child = body;
        Refresh();
    }

    private void AddTab(StackPanel tabs, string label, CommMessageChannel channel, ScriptWindowPalette palette)
    {
        var button = new Button { Content = label, Padding = new Thickness(2, 1), MinWidth = 0,
            MinHeight = 0, FontSize = 11, Foreground = palette.Text, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0) };
        button.Click += (_, _) => { _selectChannel(channel); Refresh(); };
        _tabs.Add(channel, button);
        tabs.Children.Add(button);
    }

    public void Refresh()
    {
        var channel = _selectedChannel();
        foreach (var (tabChannel, button) in _tabs)
        {
            bool selected = tabChannel == channel;
            button.Foreground = selected ? Brushes.White : Brushes.Gray;
            button.BorderBrush = selected ? _accent : Brushes.Transparent;
            button.BorderThickness = new Thickness(0, 0, 0, selected ? 2 : 0);
        }
        _composer.IsVisible = channel != CommMessageChannel.Event;
        _target.IsVisible = channel == CommMessageChannel.Private;
        if (!_target.IsFocused) _target.Text = _privateTarget();
        _message.Watermark = channel switch
        {
            CommMessageChannel.Subspace => "Send subspace message",
            CommMessageChannel.Private => "Send private message",
            _ => "Send fedcomm message",
        };
        _renderLog(_log, _viewer, channel);
    }

    public void RefreshIfSelected(CommMessageChannel channel)
    {
        if (_selectedChannel() == channel) Refresh();
    }

    public void FocusComposer()
    {
        if (_selectedChannel() == CommMessageChannel.Event) _log.Focus();
        else _message.Focus();
    }

    private async Task SendAsync()
    {
        string message = (_message.Text ?? string.Empty).Trim();
        if (message.Length == 0) return;
        string target = _target.Text ?? string.Empty;
        if (_selectedChannel() == CommMessageChannel.Private && string.IsNullOrWhiteSpace(target))
        {
            _target.Focus();
            return;
        }
        _setPrivateTarget(target);
        if (await _send(_selectedChannel(), target, message))
        {
            _message.Text = string.Empty;
            _message.Focus();
        }
    }
}
