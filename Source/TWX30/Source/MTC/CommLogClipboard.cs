using Avalonia.Controls;
using Avalonia.Input;

namespace MTC;

internal static class CommLogClipboard
{
    public static void Attach(SelectableTextBlock log)
    {
        log.Focusable = true;
        var copy = new MenuItem { Header = "Copy" };
        copy.Click += async (_, _) => await CopyAsync(log);
        var selectAll = new MenuItem { Header = "Select All" };
        selectAll.Click += (_, _) => log.SelectAll();
        log.ContextMenu = new ContextMenu { Items = { copy, selectAll } };
        log.KeyDown += async (_, e) =>
        {
            bool primary = e.KeyModifiers.HasFlag(KeyModifiers.Control) ||
                           e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            if (!primary) return;
            if (e.Key == Key.A)
            {
                log.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.C && !string.IsNullOrEmpty(log.SelectedText))
            {
                e.Handled = true;
                await CopyAsync(log);
            }
        };
    }

    private static async Task CopyAsync(SelectableTextBlock log)
    {
        if (!string.IsNullOrEmpty(log.SelectedText))
            await ClipboardHelper.TrySetTextAsync(log, log.SelectedText);
    }
}
