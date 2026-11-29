using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MTC;

AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

string directory = Path.Combine(Path.GetTempPath(), "mtc-bubble-finder-" + Guid.NewGuid().ToString("N"), "test-game");
var window = new BubblesWindow(() => null, () => 1, null, () => 5, () => 100,
    getGameDirectory: () => directory) { Width = 980, Height = 650 };

try
{
    window.Show();
    Type windowType = typeof(BubblesWindow);
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    object state = windowType.GetField("_bubbleTab", PrivateInstance)!.GetValue(window)!;
    var rows = (IList)state.GetType().GetProperty("Rows")!.GetValue(state)!;
    var rowHost = (StackPanel)state.GetType().GetProperty("RowHost")!.GetValue(state)!;
    object NewRow(ushort door, ushort[] sectors) => Activator.CreateInstance(
        windowType.GetNestedType("FinderRow", BindingFlags.NonPublic)!,
        [door, sectors[^1], (ushort)sectors.Length, (ushort)2, 4, 8, sectors, new[] { door }, false, false])!;
    var first = NewRow(53001, [15, 21, 48]);
    var second = NewRow(53002, [53, 55, 54]);
    rows.Add(first);
    rows.Add(second);
    for (ushort door = 53003; door <= 53014; door++)
        rows.Add(NewRow(door, [15, 21, 48]));

    void Select(object row)
    {
        windowType.GetMethod("SelectRow", PrivateInstance)!.Invoke(window, [state, row, false]);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    Button ActionIn(int row) => rowHost.Children[row].GetVisualDescendants().OfType<Button>().Single();
    Select(first);
    var firstAction = ActionIn(0);
    Check(!rowHost.Children[1].GetVisualDescendants().OfType<Button>().Any(), "Unselected bubble had an action");
    Point origin = firstAction.TranslatePoint(default, rowHost.Children[0])!.Value;
    Check(origin.X > rowHost.Children[0].Bounds.Width / 2 &&
          origin.X + firstAction.Bounds.Width <= rowHost.Children[0].Bounds.Width,
        "Actions button was clipped or not on the right at minimum window width");
    Check(firstAction.Content is Avalonia.Controls.Shapes.Path { Width: 12, Height: 12 } &&
          Equals(firstAction.Background, Brushes.Transparent) && firstAction.BorderThickness == new Thickness(0),
        "Actions glyph was not compact and borderless");

    Point CellOrigin(Control cell, Control relativeTo) => cell.TranslatePoint(default, relativeTo)!.Value;
    var header = (Grid)window.GetVisualDescendants().OfType<TextBlock>().Single(label => label.Text == "Entrance").GetVisualParent()!;
    foreach (Control card in rowHost.Children)
    {
        var cells = card.GetVisualDescendants().OfType<Grid>().First().Children.OfType<TextBlock>().ToArray();
        double rowCenter = card.Bounds.Height / 2;
        Check(cells.All(cell => Math.Abs(CellOrigin(cell, card).Y + cell.Bounds.Height / 2 - rowCenter) <= 1),
            "Bubble card text did not share a vertical centerline");
        Check(cells.All(cell => Math.Abs(CellOrigin(cell, window).X -
            CellOrigin(header.Children.Single(label => Grid.GetColumn(label) == Grid.GetColumn(cell)), window).X) <= 0.5),
            "Bubble card columns did not line up with the header");
    }

    Select(second);
    Check(!rowHost.Children[0].GetVisualDescendants().OfType<Button>().Any(), "Old selection retained its action");
    var actions = ActionIn(1);
    Check(Equals(ToolTip.GetTip(actions), "Actions"), "Actions tooltip is missing");
    if (args.Length == 1)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        bitmap.Render(window);
        bitmap.Save(args[0]);
    }
    var flyout = (MenuFlyout)actions.Flyout!;
    Point click = actions.TranslatePoint(new Point(actions.Bounds.Width / 2, actions.Bounds.Height / 2), window)!.Value;
    window.MouseDown(click, MouseButton.Left, RawInputModifiers.LeftMouseButton);
    window.MouseUp(click, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
    Check(flyout.IsOpen, "Actions menu did not open");
    var entries = flyout.Items.OfType<MenuItem>().ToArray();
    Check(entries.Select(entry => entry.Header).SequenceEqual(new object[] { "Actions", "Copy Sectors", "Save Sectors" }),
        "Unexpected Actions menu entries");
    entries[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    Check(await window.Clipboard!.TryGetTextAsync() == "53 55 54", "Copy exported the wrong selection");
    flyout.Hide();

    FilePickerSaveOptions? observedOptions = null;
    var folder = Fake<IStorageFolder>((method, _) => method == "get_Path" ? new Uri(directory) : null);
    string path = Path.Combine(directory, "existing.list");
    var file = Fake<IStorageFile>((method, _) => method switch
    {
        "get_Name" => Path.GetFileName(path),
        nameof(IStorageFile.OpenWriteAsync) => Task.FromResult<Stream>(File.OpenWrite(path)),
        _ => null,
    });
    bool canceled = false;
    var provider = Fake<IStorageProvider>((method, args) => method switch
    {
        "get_CanSave" => true,
        nameof(IStorageProvider.TryGetFolderFromPathAsync) => ResolveFolder((Uri)args![0]!),
        nameof(IStorageProvider.SaveFilePickerAsync) => SavePicker((FilePickerSaveOptions)args![0]!),
        _ => throw new NotSupportedException(method),
    });
    Task<IStorageFolder?> ResolveFolder(Uri location)
    {
        Check(location.LocalPath.TrimEnd('/') == directory && Directory.Exists(directory), "Save picker used the wrong game directory");
        return Task.FromResult<IStorageFolder?>(folder);
    }
    Task<IStorageFile?> SavePicker(FilePickerSaveOptions options)
    {
        observedOptions = options;
        if (canceled)
            return Task.FromResult<IStorageFile?>(null);
        File.WriteAllText(path, "100000\n100001\n100002\n100003\n");
        return Task.FromResult<IStorageFile?>(file);
    }

    Task Export() => (Task)windowType.GetMethod("SaveBubbleSectorsAsync", PrivateInstance)!.Invoke(window, [state, second, provider])!;
    // Pump the Avalonia dispatcher for continuations from asynchronous file writes.
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    async Task CheckExport()
    {
        await Export();
        Check(observedOptions is { SuggestedFileName: "bubble-53002", DefaultExtension: "list", ShowOverwritePrompt: true } &&
              ReferenceEquals(observedOptions.SuggestedStartLocation, folder), "Unexpected save picker options");
        Check(File.ReadAllText(path) == "53\n55\n54\n", "Saved list did not replace the previous contents");
        canceled = true;
        await Export();
        Check(File.ReadAllText(path) == "53\n55\n54\n", "Canceling changed the saved list");
    }
    var export = CheckExport();
    if (!export.IsCompleted)
    {
        using var poll = DispatcherTimer.Run(() =>
        {
            if (!export.IsCompleted)
                return true;
            timeout.Cancel();
            return false;
        }, TimeSpan.FromMilliseconds(10));
        Dispatcher.UIThread.MainLoop(timeout.Token);
    }
    Check(export.IsCompleted, "Export did not finish");
    export.GetAwaiter().GetResult();
    Console.WriteLine("PASS selection-only Actions menu, compact layout, copy, game-folder save, overwrite and cancel");
}
finally
{
    window.Close();
    string root = Path.GetDirectoryName(directory)!;
    if (Directory.Exists(root))
        Directory.Delete(root, recursive: true);
}

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

static T Fake<T>(Func<string, object?[]?, object?> invoke) where T : class
{
    T proxy = DispatchProxy.Create<T, StorageProxy>();
    ((StorageProxy)(object)proxy).Handle = invoke;
    return proxy;
}

public class StorageProxy : DispatchProxy
{
    public Func<string, object?[]?, object?> Handle { get; set; } = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => Handle(method!.Name, args);
}
