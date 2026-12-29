using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Controls;

/// <summary>
/// Shows the shell's screen, and keeps the ones behind it (and each tab's) as they were, out of sight: going back or
/// changing tabs shows a screen that is already there, at the same place in its list, instead of building it again.
/// A screen the shell lets go of (<see cref="PhoneShell.Gone"/>) goes from here too.
/// </summary>
public sealed class PageHost : Panel
{
    public static readonly StyledProperty<PhoneShell?> ShellProperty = AvaloniaProperty.Register<PageHost, PhoneShell?>(nameof(Shell));

    private readonly Dictionary<PhonePage, Control> pages = [];

    public PageHost() => ClipToBounds = true;

    public PhoneShell? Shell
    {
        get => GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    /// <summary>The screens built so far, shown or not.</summary>
    public int Kept => pages.Count;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // The screens' templates sit with the shell's view, which is only known from here on.
        Show();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ShellProperty)
            return;
        if (change.OldValue is PhoneShell was)
        {
            was.PropertyChanged -= Changed;
            was.Gone -= LetGo;
        }
        foreach (var page in pages.Keys.ToList())
            LetGo(page);
        if (change.NewValue is not PhoneShell shell)
            return;
        shell.PropertyChanged += Changed;
        shell.Gone += LetGo;
        Show();
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhoneShell.Current))
            Show();
    }

    private void Show()
    {
        if (VisualRoot is null || Shell?.Current is not { } page)
            return;
        if (!pages.TryGetValue(page, out var view))
        {
            view = this.FindDataTemplate(page)?.Build(page) ?? new TextBlock { Text = page.Title };
            view.DataContext = page;
            pages[page] = view;
            Children.Add(view);
        }
        foreach (var (other, shown) in pages)
            shown.IsVisible = other == page;
    }

    private void LetGo(PhonePage page)
    {
        if (!pages.Remove(page, out var view))
            return;
        Children.Remove(view);
        view.DataContext = null;
    }
}
