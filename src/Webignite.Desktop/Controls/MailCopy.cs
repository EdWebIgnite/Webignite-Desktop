using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using TheArtOfDev.HtmlRenderer.Avalonia;
using Webignite.Core.Writing;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Copying out of a mail being read. The part that draws a mail has a copy of its own, which often left nothing
/// on Windows' clipboard and, when it did, left text full of web codes ("Hi&amp;nbsp;Ronald"). So its own menu is
/// switched off and Ctrl+C and the right-click menu here do the copying: the selected words go to the clipboard
/// as plain text, as everywhere else in the app, and the same selection with its bold, links and lists is kept
/// for pasting into a mail or a note in Webignite.
/// </summary>
public static class MailCopy
{
    public static void Attach(HtmlPanel panel)
    {
        panel.IsContextMenuEnabled = false;
        MailParagraph.Attach(panel);
        panel.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            var copy = (e.Key == Key.C && e.KeyModifiers == Here.MainKey) || (e.Key == Key.Insert && e.KeyModifiers == Here.MainKey);
            if (!copy)
                return;
            e.Handled = true;
            CopyAsync(panel).Forget("Copying from a mail", tell: true);
        }, RoutingStrategies.Tunnel);
        panel.ContextRequested += (_, e) =>
        {
            var copy = new MenuItem { Header = "Copy", InputGesture = new KeyGesture(Key.C, Here.MainKey), IsEnabled = !string.IsNullOrEmpty(panel.SelectedText) };
            copy.Click += (_, _) => CopyAsync(panel).Forget("Copying from a mail", tell: true);
            new ContextMenu { ItemsSource = new[] { copy } }.Open(panel);
            e.Handled = true;
        };
    }

    private static async Task CopyAsync(HtmlPanel panel)
    {
        var selected = panel.SelectedText;
        if (string.IsNullOrEmpty(selected) || TopLevel.GetTopLevel(panel)?.Clipboard is not { } clipboard)
            return;
        var text = RichHtml.Uncoded(selected);
        if (!await ClipboardText.SetTextAsync(clipboard, text))
        {
            App.Services?.ShowNote?.Invoke("Not copied", "Windows' clipboard is being used by another program. Try again in a moment.", null);
            return;
        }
        // With its formatting, for a paste inside the app.
        if (panel.SelectedHtml is { Length: > 0 } html)
            RichTextEditor.Remember(text, RichHtml.Read(html));
    }
}

/// <summary>Putting text on Windows' clipboard so that it gets there.</summary>
public static class ClipboardText
{
    /// <summary>
    /// Sets the clipboard's text. Another program can hold the clipboard for a moment (a clipboard manager, remote
    /// desktop), so it is tried a few times. False when it still couldn't be set.
    /// </summary>
    public static Task<bool> SetTextAsync(IClipboard clipboard, string text) => TryAsync(() => clipboard.SetTextAsync(text));

    /// <summary>Sets a picture on the clipboard. False when it couldn't be read or set.</summary>
    public static async Task<bool> SetPictureAsync(IClipboard clipboard, byte[] picture)
    {
        try
        {
            using var data = new MemoryStream(picture);
            var bitmap = new Avalonia.Media.Imaging.Bitmap(data); // the clipboard keeps it
            return await TryAsync(() => clipboard.SetBitmapAsync(bitmap));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    private static async Task<bool> TryAsync(Func<Task> set)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                await set();
                return true;
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or TimeoutException)
            {
                await Task.Delay(60);
            }
        }
        return false;
    }
}
