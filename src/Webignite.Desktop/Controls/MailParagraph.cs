using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using TheArtOfDev.HtmlRenderer.Avalonia;
using Webignite.Data;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Three clicks in a mail being read pick the whole paragraph. The part that draws a mail knows only the double
/// click: a third one let go of the word. It has no way in for this, so the paragraph's words are marked through its
/// own insides. Should a newer version of it change those, three clicks pick nothing and its test fails.
/// </summary>
internal static class MailParagraph
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Attach(HtmlPanel panel)
    {
        var clicks = new ClickRun();
        var holding = false;
        panel.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            holding = clicks.Count(panel, e) >= 3 && e.GetCurrentPoint(panel).Properties.IsLeftButtonPressed;
            // Pressed on a word that is picked, it would be let go again with the button.
            if (holding)
                panel.ClearSelection();
        }, RoutingStrategies.Tunnel);
        // After its own answer to the press, which lets go of everything.
        panel.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (holding)
                Pick(panel, e.GetPosition(panel));
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        // The hand moving a little before the button is up would pick a word again.
        panel.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (holding && e.GetCurrentPoint(panel).Properties.IsLeftButtonPressed)
                e.Handled = true;
        }, RoutingStrategies.Tunnel);
        panel.AddHandler(InputElement.PointerReleasedEvent, (_, _) => holding = false, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>Picks the paragraph at a place in the panel. False when there are no words there.</summary>
    internal static bool Pick(HtmlPanel panel, Point at)
    {
        try
        {
            if (Get(panel.Container, "HtmlContainerInt") is not { } inside || Get(inside, "Root") is not { } root
                || Get(inside, "_selectionHandler") is not { } handler || WordAt(root, at - panel.Container.ScrollOffset) is not { } word)
                return false;
            var block = Get(Get(word, "OwnerBox")!, "ContainingBlock")!;
            var words = new List<object>();
            Collect(block, block, words);
            // A mail in plain text is one block with its line breaks among the words.
            var place = words.IndexOf(word);
            if (place < 0)
                return false;
            var first = place;
            while (first > 0 && !IsBreak(words[first - 1]))
                first--;
            var last = place;
            while (last < words.Count - 1 && !IsBreak(words[last + 1]))
                last++;
            foreach (var one in words[first..(last + 1)])
                Property(one, "Selection")!.SetValue(one, handler);
            panel.InvalidateVisual();
            return true;
        }
        catch (Exception e) when (e is TargetInvocationException or NullReferenceException or ArgumentException or MissingMemberException)
        {
            AppLog.Write("Picking a paragraph in a mail", e);
            return false;
        }
    }

    private static object? WordAt(object root, Point at)
    {
        var tools = root.GetType().Assembly.GetType("TheArtOfDev.HtmlRenderer.Core.Utils.DomUtils", throwOnError: true)!;
        var find = tools.GetMethods(Any).Single(m => m.Name == "GetCssBoxWord" && m.GetParameters()[0].ParameterType.IsInstanceOfType(root));
        var place = Activator.CreateInstance(find.GetParameters()[1].ParameterType, at.X, at.Y);
        if (find.Invoke(null, [root, place]) is { } word)
            return word;
        // Beside the words, on the same line.
        if (tools.GetMethod("GetCssLineBox", Any)!.Invoke(null, [root, place]) is not { } line || (double)Get(line, "LineBottom")! < at.Y)
            return null;
        return ((IEnumerable)Get(line, "Words")!).Cast<object>().FirstOrDefault();
    }

    // The words of a paragraph in the order they read, without those of a table or list inside it.
    private static void Collect(object box, object block, List<object> words)
    {
        foreach (var word in (IEnumerable)Get(box, "Words")!)
        {
            if (ReferenceEquals(box, block) || ReferenceEquals(Get(box, "ContainingBlock"), block))
                words.Add(word);
        }
        foreach (var inner in (IEnumerable)Get(box, "Boxes")!)
            Collect(inner, block, words);
    }

    private static bool IsBreak(object word) => Get(word, "IsLineBreak") is true;

    private static object? Get(object of, string name) =>
        Property(of, name) is { } property ? property.GetValue(of)
        : of.GetType().GetField(name, Any) is { } field ? field.GetValue(of)
        : throw new MissingMemberException(of.GetType().Name, name);

    private static PropertyInfo? Property(object of, string name) => of.GetType().GetProperty(name, Any);
}
