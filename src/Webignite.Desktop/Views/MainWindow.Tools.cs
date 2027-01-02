using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// The small tools from the sidebar, each in a window of its own. Clicking one that is open brings it forward;
/// they all close with the app.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<ToolKind, ToolWindow> toolWindows = [];
    // From another program: the window that was in front is remembered, so the snippet picked is pasted there.
    private void ShowSnippetsFromAnywhere(AppServices services)
    {
        var typingIn = OperatingSystem.IsWindows() ? Files.PasteElsewhere.WindowInFront() : OperatingSystem.IsMacOS() ? Files.MacPaste.ProgramInFront() : IntPtr.Zero;
        if (toolWindows.TryGetValue(ToolKind.Snippets, out var already))
        {
            // One being written there isn't thrown away: the window comes forward with it.
            if (already.Tools.Snippets.IsEditingSnippet)
            {
                Front.Bring(already);
                return;
            }
            already.Close();
        }
        var window = ShowTool(ToolKind.Snippets, services, owned: false);
        if (window.View is SnippetsView view)
            view.PasteInto = typingIn;
        window.Tools.Snippets.SnippetsPaste = typingIn != IntPtr.Zero;
        window.Topmost = true;
        window.Activate();
    }

    private void WireTools(AppServices services)
    {
        services.Go.CompareAction = (left, right) => ShowTool(ToolKind.Compare, services).Tools.Compare.StartCompare(left, right);
        services.Go.DuplicatesAction = folder => ShowTool(ToolKind.Duplicates, services).Tools.Duplicates.StartDuplicates(folder);
        services.Go.TidyAction = folder => ShowTool(ToolKind.Tidy, services).Tools.Tidy.StartTidy(folder);
        services.Go.LetterAction = client => ShowTool(ToolKind.Letters, services).Tools.Letters.StartFor(client);
        services.Go.DesignAction = kind => ShowTool(ToolKind.Design, services).Tools.Design.ShowKindCommand.Execute(kind);
        services.Go.MainToFrontAction = () => Front.Bring(this);
        OnShortcut(Webignite.Core.Tools.GlobalShortcut.Snippets, () => ShowSnippetsFromAnywhere(services));
        services.Go.OpenToolAction = kind => ShowTool(kind, services);
        ClosesAlong(() =>
        {
            foreach (var open in toolWindows.Values.ToList())
                open.Close();
        });
    }

    /// <summary>Opens a tool, or brings its window forward. Returns the window, for the screenshot tool.</summary>
    public ToolWindow ShowTool(ToolKind kind, AppServices services, bool owned = true)
    {
        if (toolWindows.TryGetValue(kind, out var open))
        {
            Front.Bring(open);
            return open;
        }
        var window = new ToolWindow(kind, new ToolsViewModel(services));
        window.Closed += (_, _) => toolWindows.Remove(kind);
        toolWindows[kind] = window;
        // A tool that fills a big window stands on its own, so this window can come in front of it again
        // (to show what it saved, say). The small ones float over this window.
        if (owned && !window.Fills)
            window.Show(this);
        else
            window.Show();
        return window;
    }
}
