using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// What you can do to the picked mail: Archive, Delete, Flag, Read, Category, Snooze and Move. The same buttons work
/// for one message or many. They sit in the ribbon while Mail is on screen under the tabs: an icon over its name
/// (<see cref="Big"/>), or only the small icon while the ribbon is folded. Anywhere with no ribbon (the side menu, the
/// dock alone, Mail in a window of its own or beside another page) they are a row of small icons over the mail.
/// </summary>
public sealed class MailActionsView : UserControl
{
    public static readonly StyledProperty<bool> BigProperty = AvaloniaProperty.Register<MailActionsView, bool>(nameof(Big));

    private readonly List<(Button Button, Icon Icon, TextBlock Name)> buttons = [];
    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private MailViewModel? mail;

    public MailActionsView()
    {
        Add("Archive", "Archive", "Archive (E)", m => m.ArchiveCommand.Execute(null));
        Add("Delete", "Trash", "Delete (Delete key)", m => m.DeleteCommand.Execute(null));
        row.Children.Add(new Rectangle { Classes = { "toolgap" } });
        Add("Flag", "Flag", "Important on or off (I)", m => m.ToggleImportantCommand.Execute(null));
        Add("Read or unread", "MailOpen", "Read or unread (U)", m => m.ToggleReadCommand.Execute(null));
        AddMenu("Category", "Tag", "Categories", m => m.CategoryMenu());
        AddMenu("Snooze", "Snooze", "Snooze until later", m => m.SnoozePart.SnoozeMenu());
        AddMenu("Move", "FolderMove", "Move to a folder", m => m.MoveMenu());
        Content = row;
        Looks.Attach(this, "Mail");
        Dress();
    }

    /// <summary>An icon over its name, as the rest of the ribbon; otherwise only small icons.</summary>
    public bool Big
    {
        get => GetValue(BigProperty);
        set => SetValue(BigProperty, value);
    }

    private Button Add(string name, string icon, string tip, Action<MailViewModel>? run = null)
    {
        var picture = new Icon { Data = this.FindResource("Icon." + icon) as Geometry ?? Application.Current?.FindResource("Icon." + icon) as Geometry, HorizontalAlignment = HorizontalAlignment.Center };
        var label = new TextBlock { Classes = { "ribbonname" }, Text = name };
        var button = new Button { Content = new StackPanel { Spacing = 4, Children = { picture, label } } };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        if (run is not null)
            button.Click += (_, _) =>
            {
                if (mail is { } on)
                    run(on);
            };
        buttons.Add((button, picture, label));
        row.Children.Add(button);
        return button;
    }

    private void AddMenu(string name, string icon, string tip, Func<MailViewModel, IReadOnlyList<MailMenuItem>> items)
    {
        var menu = new FreshMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        menu.Filling += (_, _) =>
        {
            if (mail is { } on)
                MailView.Fill(menu.Items, items(on));
        };
        Add(name, icon, tip).Flyout = menu;
    }

    private void Dress()
    {
        foreach (var (button, icon, name) in buttons)
        {
            button.Classes.Set("ribbonitem", Big);
            button.Classes.Set("tool", !Big);
            icon.Size = Big ? 18 : 17;
            name.IsVisible = Big;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BigProperty)
            Dress();
    }

    // Followed only while on screen, so a view let go holds nothing of the page.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as MailViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree())
            Follow(DataContext as MailViewModel);
    }

    private void Follow(MailViewModel? now)
    {
        if (mail is not null)
            mail.PropertyChanged -= MailChanged;
        mail = now;
        if (mail is not null)
            mail.PropertyChanged += MailChanged;
        row.IsEnabled = mail?.ShowActions == true;
    }

    private void MailChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MailViewModel.ShowActions))
            row.IsEnabled = mail?.ShowActions == true;
    }
}
