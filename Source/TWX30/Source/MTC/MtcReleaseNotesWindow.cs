using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace MTC;

internal sealed class MtcReleaseNotesWindow : Window
{
    public MtcReleaseNotesWindow(string notes)
    {
        Title = $"MTC {MtcVersion.DisplayVersion} Build {MtcVersion.BuildNumber} - Release Notes";
        Width = 660;
        Height = 480;
        MinWidth = 440;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#001A22"));
        FontFamily = new FontFamily("Cascadia Code, Menlo, Consolas, Courier New, monospace");

        var close = new Button
        {
            Content = "Close",
            MinWidth = 90,
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = new SolidColorBrush(Color.Parse("#00CDC3")),
            Foreground = Brushes.Black,
        };
        close.Click += (_, _) => Close();

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 16,
        };
        layout.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock
                {
                    Text = "Release Notes",
                    FontSize = 24,
                    FontWeight = FontWeight.Bold,
                    Foreground = new SolidColorBrush(Color.Parse("#00E6DC")),
                },
                new TextBlock
                {
                    Text = $"MTC {MtcVersion.DisplayVersion}  |  Build {MtcVersion.BuildNumber}",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.Parse("#92BEC5")),
                },
            },
        });

        var body = new TextBox
        {
            Text = notes,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Padding = new Thickness(14),
            Background = new SolidColorBrush(Color.Parse("#001018")),
            Foreground = new SolidColorBrush(Color.Parse("#DCF4F7")),
            BorderBrush = new SolidColorBrush(Color.Parse("#0096A5")),
            BorderThickness = new Thickness(1),
        };
        ScrollViewer.SetVerticalScrollBarVisibility(body, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(body, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        Grid.SetRow(body, 1);
        layout.Children.Add(body);
        Grid.SetRow(close, 2);
        layout.Children.Add(close);

        Content = new Border
        {
            Padding = new Thickness(22),
            Child = layout,
        };
    }
}
