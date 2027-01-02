using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Webignite.Core.Projects;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// The Projects page. A task is dragged by any part of its row or card, as in Asana: the line shows where it will
/// land, above or below another task, at the top or end of a heading, or into a board column. Dropped on another
/// project in the sidebar, it moves there.
/// </summary>
public partial class ProjectsView : FullBleedView
{
    public ProjectsView()
    {
        InitializeComponent();
        Looks.Attach(this, "Projects");
        AddHandler(DragDrop.DragOverEvent, MatrixDraggedOver);
        AddHandler(DragDrop.DropEvent, MatrixDropped);
        // Tasks drag by any part of their row or card; headings by their name, in the list or as board columns.
        static bool Drags(object? item) => item is TaskRow { IsSubtask: false } or SectionRow { IsHeading: true } or BoardColumn { Section.IsHeading: true };
        var tasks = new DragRules
        {
            // Sorted or grouped by something else, the list keeps its order: nothing is dragged into place, as in Asana.
            CanDrag = item => Projects?.CanReorder == true && Drags(item),
            CanDrop = (item, target, below) => (item, target) switch
            {
                (TaskRow row, TaskRow on) => on != row && !on.IsSubtask && !(Projects?.Moving(row).Contains(on.Task) ?? false),
                (TaskRow, SectionRow) => below,
                (TaskRow, AddTaskRow) => !below,
                (TaskRow, BoardColumn) => true,
                (SectionRow heading, _) => Projects?.CanMoveHeading(heading, target, below) == true,
                (BoardColumn column, BoardColumn) => Projects?.CanMoveHeading(column.Section, target, below) == true,
                _ => false,
            },
            Drop = (item, target, below) =>
            {
                switch (item)
                {
                    case TaskRow row:
                        Projects?.Drop(row, target, below);
                        break;
                    case SectionRow heading:
                        Projects?.MoveHeading(heading, target, below);
                        break;
                    case BoardColumn column:
                        Projects?.MoveHeading(column.Section, target, below);
                        break;
                }
            },
            IsInto = (item, target) => item is TaskRow && target is BoardColumn,
            Across = target => target is BoardColumn,
            Label = item => item switch
            {
                TaskRow row when row.Moving.Count > 1 => $"{row.Moving.Count} tasks",
                TaskRow row => row.Title,
                SectionRow heading => heading.Name,
                BoardColumn column => column.Section.Name,
                _ => "",
            },
        };
        DragReorder.Attach(TaskList, tasks);
        DragReorder.Attach(Board, tasks with { CanDrag = item => Projects?.CanReorderBoard == true && Drags(item) });

        // The open task's subtasks drag into order; one dragged onto the list becomes a task there, and a task
        // dragged from the list onto the subtasks becomes one of them.
        DragReorder.Attach(SubtaskList, new DragRules
        {
            CanDrag = item => item is TaskRow,
            CanDrop = (item, target, _) => item is TaskRow && target is TaskRow on && on != item,
            Drop = (item, target, below) => Projects?.MoveSubtask((TaskRow)item, (TaskRow)target, below),
            Label = item => (item as TaskRow)?.Title ?? "",
        });
        foreach (var list in new Control[] { TaskList, Board })
            DropZones.Add(new DropZone(list, ProjectsViewModel.TakesSubtaskBack, (item, target) => Projects?.Unnest((TaskRow)item, target)));
        DropZones.Add(new DropZone(SubtaskArea, (item, _) => Projects?.TakesAsSubtask(item) == true, (item, _) => Projects?.MakeSubtasks((TaskRow)item))
        {
            Whole = true,
        });

        // The calendar: a task dragged onto another day is due then.
        DragReorder.Attach(CalendarGrid, new DragRules
        {
            CanDrag = item => item is TaskRow,
            IsInto = (_, target) => target is CalendarCellRow or TaskRow,
            CanDrop = (item, target, _) => item is TaskRow row && DayOf(target) is { } day && day != row.Task.Due,
            Drop = (item, target, _) =>
            {
                if (DayOf(target) is { } day)
                    Projects?.TimelinePart.MoveToDay((TaskRow)item, day);
            },
            Label = item => (item as TaskRow)?.Title ?? "",
        });
        // The timeline: a task with no date dragged from Unscheduled onto a day is due that day.
        DragReorder.Attach(UnscheduledList, new DragRules
        {
            CanDrag = item => item is TaskRow,
            CanDrop = (_, _, _) => false,
            Label = item => (item as TaskRow)?.Title ?? "",
        });
        DropZones.Add(new DropZone(TimelineColumns, (item, target) => item is TaskRow && target is TimelineDay,
            (item, target) => Projects?.TimelinePart.Schedule((TaskRow)item, (TimelineDay)target))
        {
            // Zoomed out, a column is a week or a month, so the day is where in it the task lands.
            DropAt = (item, at) => Projects?.TimelinePart.Schedule((TaskRow)item, at.X),
        });

        // The timeline's arrows are drawn once its bars are laid out: each time the bars are made again, when the
        // Timeline tab opens, and when this view is made again for a page already showing it (a tab switched back
        // to, a split, a window of its own).
        DataContextChanged += (_, _) =>
        {
            arrowsFor?.TimelinePart.TimelineLanes.CollectionChanged -= LanesChanged;
            arrowsFor?.TimelinePart.Zoomed -= ShowMiddle;
            arrowsFor = Projects;
            arrowsFor?.TimelinePart.TimelineLanes.CollectionChanged += LanesChanged;
            arrowsFor?.TimelinePart.Zoomed += ShowMiddle;
            RedrawArrows();
        };
        AttachedToVisualTree += (_, _) => RedrawArrows();
        Loaded += (_, _) => RedrawArrows();
        TimelineScroll.ScrollChanged += (_, _) =>
        {
            if (Projects is { } projects)
                projects.TimelinePart.TimelineScrollX = TimelineScroll.Offset.X;
        };
        TimelineScroll.SizeChanged += (_, e) =>
        {
            if (Projects is { } projects)
                projects.TimelinePart.ViewWidth = e.NewSize.Width;
        };
        // The timeline opens with today near its left edge, a few days in.
        TimelineScroll.PropertyChanged += (_, e) =>
        {
            // Only when it's fresh: after a drag it stays where the person left it.
            if (e.Property == ScrollViewer.ExtentProperty && TimelineScroll.Offset.X == 0 && Projects is { IsTimeline: true } projects)
                TimelineScroll.Offset = TimelineScroll.Offset.WithX(Math.Max(0, projects.TimelinePart.TodayLeft - 144));
        };

        // Files dropped on the open task are attached to it.
        TaskPane.AddHandler(DragDrop.DragOverEvent, (_, e) =>
            e.DragEffects = Projects?.HasTask == true && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        TaskPane.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (Projects is { Detail: { } task } projects && e.DataTransfer.TryGetFiles() is { } files)
                projects.FilesPart.Attach(task.Task.Id, files.Select(f => f.TryGetLocalPath()).OfType<string>());
        });

        // A picture or files pasted into the comment box are attached to the task; words paste as words.
        CommentBox.AddHandler(TextBox.PastingFromClipboardEvent, CommentPasting);

        // Files dropped on a task's row in the List, or its card on the Board, are attached to that task, as Asana's.
        foreach (var host in new Control[] { TaskList, Board })
        {
            host.AddHandler(DragDrop.DragOverEvent, FileOverTask, handledEventsToo: true);
            host.AddHandler(DragDrop.DragLeaveEvent, (_, _) => MarkFileDrop(null), handledEventsToo: true);
            host.AddHandler(DragDrop.DropEvent, FileDroppedOnTask, handledEventsToo: true);
        }

        // Narrow (a task open beside it), the list drops Priority and closes its cells up, as Asana's does.
        ListArea.SizeChanged += (_, e) => ListArea.Classes.Set("narrowlist", e.NewSize.Width < 820);

        // Ctrl+click picks a task to drag along with others, Shift+click a run of them; a plain click elsewhere lets them go.
        TaskList.AddHandler(PointerPressedEvent, PickPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        Board.AddHandler(PointerPressedEvent, PickPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        NewProjectBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Projects is { } projects)
            {
                projects.NewProjectCommand.Execute(null);
                e.Handled = true;
            }
        };
    }

    private ProjectsViewModel? Projects => DataContext as ProjectsViewModel;

    // Add task, as Asana's button: the cursor goes to the box under the first heading, ready to type.
    private void AddTaskClicked(object? sender, RoutedEventArgs e)
    {
        if (Projects is not { } projects)
            return;
        // On the board, Add task opens a card at the top of the first column, as Asana's.
        if (projects.IsBoard && projects.Columns.FirstOrDefault() is { } first)
        {
            OpenCardBox(first, top: true);
            return;
        }
        projects.ListViewCommand.Execute(null);
        if (projects.Rows.OfType<SectionRow>().FirstOrDefault(r => r.IsFolded) is { } folded && folded == projects.Rows.OfType<SectionRow>().FirstOrDefault())
            projects.Fold(folded);
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (projects.Rows.OfType<AddTaskRow>().FirstOrDefault() is { } add && TaskList.ContainerFromItem(add) is { } container
                && container.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is { } box)
            {
                box.BringIntoView();
                box.Focus();
            }
        });
    }

    private void AddHeadingClicked(object? sender, RoutedEventArgs e)
    {
        if (Projects is { IsBoard: true })
        {
            AddColumnClicked(sender, e);
            return;
        }
        NewHeadingBox.BringIntoView();
        NewHeadingBox.Focus();
    }

    // How much a task matters: High, Normal or Low, from its cell.
    private void PriorityClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not TaskRow row)
            return;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var priority in new[] { TaskPriority.High, TaskPriority.Normal, TaskPriority.Low })
        {
            var item = new MenuItem { Header = ProjectRules.Label(priority) };
            item.Click += (_, _) => row.SetPriority(priority);
            menu.Items.Add(item);
        }
        menu.ShowAt(button);
    }

    private void PickPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Projects is not { } projects || sender is not Control host || !e.GetCurrentPoint(host).Properties.IsLeftButtonPressed)
            return;
        var (_, item) = DragReorder.FindItem(host, e.Source as Visual, data => data is TaskRow);
        var ctrl = e.KeyModifiers.HasFlag(Here.MainKey);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (item is TaskRow row && (ctrl || shift))
        {
            projects.Pick(row, run: shift);
            e.Handled = true;
        }
        else if (item is not TaskRow { IsPicked: true })
            projects.ClearPicks();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Projects is { PickedCount: > 0 } projects)
        {
            projects.ClearPicks();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    // Who a task is for: the names to pick from, shown under the name clicked. Built only when clicked, so a long
    // list doesn't carry a drop-down for every row.
    private void WhoClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not TaskRow row)
            return;
        var list = new ListBox { ItemsSource = row.People, SelectedItem = row.AssignedTo, MinWidth = 180 };
        var flyout = new Flyout { Content = list, Placement = PlacementMode.BottomEdgeAlignedLeft };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is Choice<string?> picked && picked != row.AssignedTo)
                row.AssignedTo = picked;
            flyout.Hide();
        };
        flyout.ShowAt(button);
    }

    // When a task is due: a month to pick a day from, and a way to take the date off.
    private void DueClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not TaskRow row)
            return;
        var calendar = new Avalonia.Controls.Calendar { SelectedDate = row.Due, DisplayDate = row.Due ?? DateTime.Today };
        var clear = new Button { Content = "No due date", IsVisible = row.Due is not null, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        clear.Classes.Add("link");
        var flyout = new Flyout { Content = new StackPanel { Spacing = 6, Children = { calendar, clear } }, Placement = PlacementMode.BottomEdgeAlignedRight };
        calendar.SelectedDatesChanged += (_, _) =>
        {
            if (calendar.SelectedDate is { } day && day.Date != row.Due?.Date)
                row.Due = day.Date;
            flyout.Hide();
        };
        clear.Click += (_, _) =>
        {
            row.Due = null;
            flyout.Hide();
        };
        flyout.ShowAt(button);
    }
    private ProjectsViewModel? watching;
    private bool tuckedList;

    // In a narrow window, opening a task tucks the project list away (its strip brings it back), and closing the
    // task puts it back, so the task's pane has room beside the project.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (watching is not null)
            watching.PropertyChanged -= Watch;
        watching = Projects;
        if (watching is not null)
            watching.PropertyChanged += Watch;
    }

    private void Watch(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectsViewModel.IsTimeline) && Projects is { IsTimeline: true })
            RedrawArrows();
        if (e.PropertyName != nameof(ProjectsViewModel.HasTask) || Projects is not { } projects)
            return;
        var list = projects.Panels["list"];
        if (projects.HasTask && list.IsShown && Bounds.Width > 0 && Bounds.Width < 1400)
        {
            list.IsShown = false;
            tuckedList = true;
        }
        else if (!projects.HasTask && tuckedList)
        {
            list.IsShown = true;
            tuckedList = false;
        }
    }

    private void PaneResized(string pane, double width) => Projects?.Panels.Resized(pane, width);

    // One-way, so a new list of clients arriving never changes the project's client; only a real pick does.
    private void ClientPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (Projects is { } projects && ClientBox.SelectedItem is Choice<Webignite.Core.Clients.Client?> choice && choice != projects.EditClient)
            projects.PickClient(choice);
    }

    private void StatusPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (Projects is { } projects && StatusBox.SelectedItem is Choice<ProjectStatus> choice && choice != projects.EditStatus)
            projects.PickStatus(choice);
    }

    private void AddTaskKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (sender as Control)?.DataContext is AddTaskRow add)
        {
            add.AddCommand.Execute(null);
            e.Handled = true;
        }
    }

    // The board, as Asana's: "Add task" under a column or its + opens a box for a card; Enter adds it and keeps
    // the box open for the next, Esc or clicking away with nothing typed closes it.
    private void AddCardKey(object? sender, KeyEventArgs e)
    {
        if ((sender as Control)?.DataContext is not BoardColumn column)
            return;
        if (e.Key == Key.Enter)
        {
            column.Add.AddCard();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            column.Add.Title = "";
            column.Add.IsTyping = false;
            e.Handled = true;
        }
    }

    private void AddCardClicked(object? sender, RoutedEventArgs e) => OpenCardBox((sender as StyledElement)?.DataContext as BoardColumn, top: false);

    private void AddCardTopClicked(object? sender, RoutedEventArgs e) => OpenCardBox((sender as StyledElement)?.DataContext as BoardColumn, top: true);

    private void OpenCardBox(BoardColumn? column, bool top)
    {
        if (column is null)
            return;
        column.Add.AtTop = top;
        column.Add.IsTyping = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Board.ContainerFromItem(column) is { } container
                && container.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Classes.Contains("cardbox") && b.IsVisible) is { } box)
            {
                box.BringIntoView();
                box.Focus();
            }
        });
    }

    // A box rebuilt open after a card was added takes the cursor straight back.
    private void CardBoxLoaded(object? sender, RoutedEventArgs e)
    {
        AddBoxLoaded(sender, e);
    }

    private static AddTaskRow? AddOf(object? box) => (box as Control)?.DataContext switch
    {
        AddTaskRow add => add,
        BoardColumn column => column.Add,
        _ => null,
    };

    // The boxes for a new task are made again whenever the tasks are listed; the one the cursor was in gets it back.
    private void AddBoxEntered(object? sender, FocusChangedEventArgs e)
    {
        if (AddOf(sender) is { } add)
            add.HasCursor = true;
    }

    private void AddBoxLeft(object? sender, RoutedEventArgs e)
    {
        if (AddOf(sender) is { } add)
            add.HasCursor = false;
    }

    private void AddBoxLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox { IsEffectivelyVisible: true } box || AddOf(box) is not { TakesCursor: true } add)
            return;
        add.TakesCursor = false;
        box.Focus();
        box.CaretIndex = box.Text?.Length ?? 0;
    }

    private void CardBoxLeft(object? sender, RoutedEventArgs e)
    {
        AddBoxLeft(sender, e);
        if ((sender as Control)?.DataContext is BoardColumn { Add: { } add } && add.Title.Trim().Length == 0)
            add.IsTyping = false;
    }

    private void RenameColumnClicked(object? sender, RoutedEventArgs e)
    {
        if ((sender as StyledElement)?.DataContext is not BoardColumn column)
            return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Board.ContainerFromItem(column) is { } container
                && container.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Classes.Contains("columnname")) is { } box)
            {
                box.Focus();
                box.SelectAll();
            }
        });
    }

    // A click on a card opens it, as Asana's; the tick and Ctrl or Shift clicks (picking) don't.
    private void CardTapped(object? sender, TappedEventArgs e)
    {
        if (Projects is not { } projects || (sender as Control)?.DataContext is not TaskRow row
            || e.KeyModifiers.HasFlag(Here.MainKey) || e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            || (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
            return;
        projects.OpenTaskCommand.Execute(row);
    }

    private void AddColumnClicked(object? sender, RoutedEventArgs e)
    {
        if (Projects is not { } projects)
            return;
        projects.IsAddingColumn = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            NewColumnBox.BringIntoView();
            NewColumnBox.Focus();
        });
    }

    private void AddColumnKey(object? sender, KeyEventArgs e)
    {
        if (Projects is not { } projects)
            return;
        if (e.Key == Key.Enter)
        {
            projects.AddHeadingCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                NewColumnBox.BringIntoView();
                NewColumnBox.Focus();
            });
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            projects.NewHeadingName = "";
            projects.IsAddingColumn = false;
            e.Handled = true;
        }
    }

    private void ColumnBoxLeft(object? sender, RoutedEventArgs e)
    {
        if (Projects is { } projects && projects.NewHeadingName.Trim().Length == 0)
            projects.IsAddingColumn = false;
    }

    private void AddHeadingKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Projects is { } projects)
        {
            projects.AddHeadingCommand.Execute(null);
            e.Handled = true;
        }
    }

    // The task pane's lists are one-way, so a list rebuilt never changes the task; only a real pick does.
    private void HeadingPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (Projects?.Detail is { } task && HeadingBox.SelectedItem is Choice<string?> choice && choice != task.Heading)
            task.PickHeading(choice);
    }

    private void TaskClientPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (Projects?.Detail is { } task && TaskClientBox.SelectedItem is Choice<Webignite.Core.Clients.Client?> choice && choice != task.Client)
            task.PickClient(choice);
    }

    private void DocumentPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (Projects?.Detail is { } task && DocumentBox.SelectedItem is Choice<Webignite.Core.Documents.StoredDocument?> choice && choice != task.Document)
            task.PickDocument(choice);
    }

    private void PriorityFilterPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (Projects is { } projects && PriorityFilterBox.SelectedItem is Choice<TaskPriority?> choice && choice != projects.FilterPriority)
            projects.PickPriorityFilter(choice);
    }

    private void TagFilterPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (Projects is { } projects && TagFilterBox.SelectedItem is Choice<string?> choice && choice != projects.FilterTag)
            projects.PickTagFilter(choice);
    }

    // Enter adds the subtask and leaves the box ready for the next, as in Asana; Esc stops adding.
    private void AddSubtaskKey(object? sender, KeyEventArgs e)
    {
        if (Projects?.Detail is not { } task)
            return;
        if (e.Key == Key.Enter)
        {
            task.AddSubtaskCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => NewSubtaskBox.Focus());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            task.AddingSubtask = false;
            e.Handled = true;
        }
    }

    // The + by Subtasks (and in the pane's toolbar): the box to type one, with the cursor in it.
    private void AddSubtaskClicked(object? sender, RoutedEventArgs e)
    {
        if (Projects?.Detail is not { } task)
            return;
        task.StartSubtaskCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            NewSubtaskBox.BringIntoView();
            NewSubtaskBox.Focus();
        });
    }

    // The task's row or card under a drag, lit up while files from Windows are over it.
    private Border? fileDropOn;

    private static Border? TaskUnder(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>()
            .FirstOrDefault(b => b.DataContext is TaskRow && (b.Classes.Contains("taskrow") || b.Classes.Contains("boardcard")));

    private void MarkFileDrop(Border? on)
    {
        if (ReferenceEquals(on, fileDropOn))
            return;
        fileDropOn?.Classes.Remove("filedrop");
        fileDropOn = on;
        on?.Classes.Add("filedrop");
    }

    private void FileOverTask(object? sender, DragEventArgs e)
    {
        var on = e.DataTransfer.Contains(DataFormat.File) ? TaskUnder(e.Source) : null;
        MarkFileDrop(on);
        e.DragEffects = on is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void FileDroppedOnTask(object? sender, DragEventArgs e)
    {
        var on = TaskUnder(e.Source);
        MarkFileDrop(null);
        if (on?.DataContext is not TaskRow row || Projects is not { } projects || e.DataTransfer.TryGetFiles() is not { } files)
            return;
        e.Handled = true;
        projects.FilesPart.AttachTo(row, files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
    }

    private void CommentPasting(object? sender, RoutedEventArgs e)
    {
        e.Handled = true; // decided once the clipboard has been read
        CommentPasteAsync().Forget("Pasting into a comment", tell: true);
    }

    private async Task CommentPasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard || Projects is not { Detail: { } task } projects)
            return;
        var formats = await clipboard.GetDataFormatsAsync();
        var text = formats.Contains(DataFormat.Text) ? await clipboard.TryGetTextAsync() : null;
        switch (Webignite.Core.Chat.ChatRules.PasteAs(formats.Contains(DataFormat.File), formats.Contains(DataFormat.Bitmap), text))
        {
            case Webignite.Core.Chat.ChatPaste.Files:
                if (await clipboard.TryGetFilesAsync() is { } items)
                    projects.FilesPart.Attach(task.Task.Id, items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList());
                break;
            case Webignite.Core.Chat.ChatPaste.Picture:
                if (await clipboard.TryGetBitmapAsync() is { } bitmap)
                {
                    // Saved as a PNG named by the time, then attached like any file.
                    var path = Path.Combine(Path.GetTempPath(), $"Pasted picture {DateTime.Now:yyyy-MM-dd HHmmss}.png");
                    using (bitmap)
                    using (var file = File.Create(path))
                        bitmap.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                    projects.FilesPart.Attach(task.Task.Id, [path]);
                    File.Delete(path);
                }
                break;
            case Webignite.Core.Chat.ChatPaste.Text:
                CommentBox.SelectedText = text!;
                break;
        }
    }

    // Attach files to the open task: picked here, or dropped on the task pane from Windows or the Files page.
    private void AttachClicked(object? sender, RoutedEventArgs e) => AttachAsync().Forget("Attaching files", tell: true);

    private async Task AttachAsync()
    {
        if (Projects?.Detail is not { } task)
            return;
        var paths = await Webignite.Desktop.Files.Picker.Files(this, "Attach files", many: true);
        if (paths.Count > 0)
            Projects?.FilesPart.Attach(task.Task.Id, paths);
    }

    // An attached file's right-click menu: open it, show it in its folder, the task it's on, the cover, remove it.
    private void AttachmentMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not AttachmentRow row)
            return;
        var items = new List<object>();
        MenuItem Item(string header, System.Windows.Input.ICommand command)
        {
            var item = new MenuItem { Header = header, Command = command };
            items.Add(item);
            return item;
        }
        Item("Open", row.OpenCommand);
        Item("Show in its folder", row.ShowInFolderCommand);
        if (Projects?.Detail?.Task.Id != row.Task.Id)
            Item("Open the task", row.OpenTaskCommand);
        if (row.CanBeCover)
            Item("Set as cover", row.MakeCoverCommand);
        if (row.IsCover)
            Item("Remove cover", row.RemoveCoverCommand);
        items.Add(new Separator());
        Item("Remove the file", row.RemoveCommand);
        new ContextMenu { ItemsSource = items }.Open(sender as Control);
        e.Handled = true;
    }

    // A task's time is saved when its box is left, or with Enter, never at each key.
    private void DueTimeLeft(object? sender, RoutedEventArgs e) => ((sender as Control)?.DataContext as TaskDetail)?.SaveDueTime();

    private void DueTimeKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            DueTimeLeft(sender, e);
    }

    // Ctrl+Enter posts the comment, as in Asana; Enter alone is a new line.
    private void CommentKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(Here.MainKey) && Projects?.Detail is { } task)
        {
            task.PostCommentCommand.Execute(null);
            e.Handled = true;
        }
    }

    // After picking who to mention, typing carries on at the end of the comment.
    private void MentionClicked(object? sender, RoutedEventArgs e)
    {
        CommentBox.Focus();
        CommentBox.CaretIndex = CommentBox.Text?.Length ?? 0;
    }

    // A comment's right-click menu: copy it, and change or delete my own.
    private void FeedMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not FeedRow { IsComment: true } row)
            return;
        var copy = new MenuItem { Header = "Copy" };
        copy.Click += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, row.Text).Forget("Copying a comment");
        };
        var items = new List<object> { copy };
        if (row.IsMine)
        {
            var edit = new MenuItem { Header = "Edit", Command = row.EditCommand };
            edit.Click += (_, _) => CommentBox.Focus();
            items.Add(edit);
            items.Add(new MenuItem { Header = "Remove", Command = row.DeleteCommand });
        }
        new ContextMenu { ItemsSource = items }.Open(sender as Control);
        e.Handled = true;
    }

    private void ProjectBold(object? sender, RoutedEventArgs e) => ProjectDescriptionEditor.ToggleBold();
    private void ProjectItalic(object? sender, RoutedEventArgs e) => ProjectDescriptionEditor.ToggleItalic();
    private void ProjectUnderline(object? sender, RoutedEventArgs e) => ProjectDescriptionEditor.ToggleUnderline();
    private void ProjectBullets(object? sender, RoutedEventArgs e) => ProjectDescriptionEditor.ToggleList(Webignite.Core.Writing.ListKind.Bullet);
    private void ProjectNumbers(object? sender, RoutedEventArgs e) => ProjectDescriptionEditor.ToggleList(Webignite.Core.Writing.ListKind.Number);

    private void StartLinkClicked(object? sender, RoutedEventArgs e)
    {
        if (Projects is not { } projects)
            return;
        projects.OverviewPart.IsAddingLink = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => LinkUrlBox.Focus());
    }

    private void LinkKey(object? sender, KeyEventArgs e)
    {
        if (Projects is not { } projects)
            return;
        if (e.Key == Key.Enter)
        {
            projects.OverviewPart.AddLinkCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            projects.OverviewPart.CancelLinkCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void MilestoneKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Projects is { } projects)
        {
            projects.OverviewPart.AddMilestoneCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void DescriptionBold(object? sender, RoutedEventArgs e) => DescriptionEditor.ToggleBold();
    private void DescriptionItalic(object? sender, RoutedEventArgs e) => DescriptionEditor.ToggleItalic();
    private void DescriptionUnderline(object? sender, RoutedEventArgs e) => DescriptionEditor.ToggleUnderline();
    private void DescriptionBullets(object? sender, RoutedEventArgs e) => DescriptionEditor.ToggleList(Webignite.Core.Writing.ListKind.Bullet);
    private void DescriptionNumbers(object? sender, RoutedEventArgs e) => DescriptionEditor.ToggleList(Webignite.Core.Writing.ListKind.Number);

    /// <summary>The templates to start a project from, then removing one.</summary>
    private void TemplatesOpening(object? sender, EventArgs e)
    {
        if (Projects is not { } projects || sender is not MenuFlyout flyout)
            return;
        flyout.Items.Clear();
        var gallery = new MenuItem { Header = "Template gallery…" };
        ToolTip.SetTip(gallery, "Start from one of the templates that come with the app, or one of your own");
        gallery.Click += (_, _) => projects.ShowTemplates();
        flyout.Items.Add(gallery);
        flyout.Items.Add(new Separator());
        foreach (var template in projects.Templates)
        {
            var item = new MenuItem { Header = $"New from {template.Name}" };
            ToolTip.SetTip(item, $"{template.Headings.Count} headings, {template.Tasks.Count} tasks. Uses the name typed, if any; dates count from today.");
            item.Click += (_, _) => projects.NewFromTemplate(template);
            flyout.Items.Add(item);
        }
        if (projects.Templates.Count == 0)
        {
            flyout.Items.Add(new MenuItem { Header = "No templates yet. Open a project and click Save as template.", IsEnabled = false });
            return;
        }
        flyout.Items.Add(new Separator());
        var remove = new MenuItem { Header = "Remove a template" };
        foreach (var template in projects.Templates)
        {
            var item = new MenuItem { Header = template.Name };
            item.Click += (_, _) => projects.RemoveTemplate(template);
            remove.Items.Add(item);
        }
        flyout.Items.Add(remove);
    }

    // Right-click on a task, wherever it shows (the list, the board, the calendar, My day, the matrix): when it's due,
    // the diary, its client and who it waits on (TaskMenus), then moving it under another heading, a
    // milestone, and Remove.
    private void TaskMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (Projects is not { } projects || (sender as Control)?.DataContext is not TaskRow row || App.Services is not { } services)
            return;
        var lines = new List<MenuLine>(TaskMenus.For(services, services.Projects.GetTask(row.Task.Id) ?? row.Task)) { MenuLine.Separator };
        if (row.Section is not null)
            lines.Add(MenuLine.Sub("Move to", [.. projects.Sections.Where(s => s != row.Section)
                .Select(section => new MenuLine(section.IsHeading ? section.Name : "Not under a heading", () => projects.MoveTo(row, section)))], "No other heading"));
        lines.Add(new(row.IsMilestone ? "Make it a task again" : "Mark as milestone", () => projects.OverviewPart.SetMilestone(row, !row.IsMilestone)));
        lines.Add(MenuLine.Separator);
        lines.Add(new("Remove the task", () => row.DeleteCommand.Execute(null)));
        e.Handled = Menus.Show(sender as Control, lines);
    }

    // The calendar day a task lands on: the day itself, or the day of the task it's dropped on.
    private static DateOnly? DayOf(object target) => target switch
    {
        CalendarCellRow cell => cell.Day,
        TaskRow { Task.Due: { } due } => due,
        _ => null,
    };

    private void DayAddKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || (sender as Control)?.DataContext is not CalendarCellRow cell)
            return;
        e.Handled = true;
        Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<Popup>(sender as Control)?.Close();
        cell.AddCommand.Execute(null);
    }

    // A timeline bar dragged a day at a time: the whole bar moves, an end stretches it. A press and release
    // without moving opens the task.
    private BarDrag? barDrag;

    private sealed record BarDrag(Border Bar, StackPanel Holder, TimelineBarRow Row, BarEdge Edge, double StartX, double Width, Thickness Margin, double DayWidth)
    {
        public int Days { get; set; }
        public bool Moved { get; set; }
    }

    private void BarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border pressed || !e.GetCurrentPoint(pressed).Properties.IsLeftButtonPressed)
            return;
        var bar = pressed.Classes.Contains("timelinebar") ? pressed : pressed.FindAncestorOfType<Border>() is { } outer && outer.Classes.Contains("timelinebar") ? outer : null;
        if (bar?.DataContext is not TimelineBarRow row || bar.Parent is not StackPanel holder)
            return;
        var edge = (pressed.Tag as string) switch { "start" => BarEdge.Start, "end" => BarEdge.End, _ => BarEdge.Move };
        barDrag = new BarDrag(bar, holder, row, edge, e.GetPosition(TimelineColumns).X, bar.Width, holder.Margin, row.Page.TimelinePart.DayWidth);
        e.Pointer.Capture(pressed);
        e.Handled = true;
    }

    private void BarMoved(object? sender, PointerEventArgs e)
    {
        if (barDrag is not { } drag)
            return;
        var dx = e.GetPosition(TimelineColumns).X - drag.StartX;
        if (Math.Abs(dx) > 3)
            drag.Moved = true;
        var day = drag.DayWidth;
        var days = (int)Math.Round(dx / day);
        var least = drag.Row.Least;
        switch (drag.Edge)
        {
            case BarEdge.Move:
                break;
            case BarEdge.Start:
                days = Math.Min(days, (int)Math.Round((drag.Width - least) / day));
                break;
            case BarEdge.End:
                days = Math.Max(days, -(int)Math.Round((drag.Width - least) / day));
                break;
        }
        drag.Days = days;
        drag.Holder.Margin = drag.Edge == BarEdge.End ? drag.Margin : new Thickness(drag.Margin.Left + days * day, drag.Margin.Top, drag.Margin.Right, drag.Margin.Bottom);
        drag.Bar.Width = drag.Edge switch
        {
            BarEdge.Start => drag.Width - days * day,
            BarEdge.End => drag.Width + days * day,
            _ => drag.Width,
        };
        e.Handled = true;
    }

    private void BarReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (barDrag is not { } drag)
            return;
        barDrag = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (!drag.Moved)
            Projects?.OpenTaskCommand.Execute(drag.Row.Row);
        else if (drag.Days == 0)
            Restore(drag);
        else
            Projects?.TimelinePart.DragBar(drag.Row, drag.Days, drag.Edge);
    }

    private void BarLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (barDrag is { } drag)
        {
            barDrag = null;
            Restore(drag);
        }
    }

    private static void Restore(BarDrag drag)
    {
        drag.Holder.Margin = drag.Margin;
        drag.Bar.Width = drag.Width;
    }

    private void BarMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (Projects is not { } projects || (sender as Control)?.DataContext is not TimelineBarRow bar)
            return;
        var open = new MenuItem { Header = "Open the task" };
        open.Click += (_, _) => projects.OpenTaskCommand.Execute(bar.Row);
        var clear = new MenuItem { Header = "Take its dates off" };
        clear.Click += (_, _) => projects.TimelinePart.ClearDates(bar.Row);
        new ContextMenu { ItemsSource = new object[] { open, clear } }.Open(sender as Control);
        e.Handled = true;
    }

    // The tasks the open one could wait on: listed as it opens, and found by typing.
    private void DependencyOpened(object? sender, EventArgs e)
    {
        if (Projects?.Detail is not { } detail || sender is not Flyout { Content: Panel list })
            return;
        detail.DependencyWords = "";
        detail.FindDependencies();
        list.Children.OfType<TextBox>().FirstOrDefault()?.Focus();
    }

    private void DependencyPicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DependencyChoice choice } button || Projects?.Detail is not { } detail)
            return;
        button.FindLogicalAncestorOfType<Popup>()?.Close();
        detail.AddDependency(choice.Id);
    }

    // The marker on a timeline bar: the task in the other project it waits on or holds up; a menu when there are more.
    private void ElsewhereClicked(object? sender, RoutedEventArgs e)
    {
        if (Projects is not { } projects || sender is not Button { DataContext: TimelineBarRow bar } button)
            return;
        if (bar.Elsewhere.Count == 1)
        {
            projects.OpenTaskById(bar.Elsewhere[0].TaskId);
            return;
        }
        var items = new List<object>();
        foreach (var link in bar.Elsewhere)
        {
            var item = new MenuItem { Header = link.Text };
            item.Click += (_, _) => projects.OpenTaskById(link.TaskId);
            items.Add(item);
        }
        new ContextMenu { ItemsSource = items }.Open(button);
    }

    // A custom field's cell in the list: a choice picks from its options; text, a number or a date is typed.
    private void FieldCellClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not FieldCell cell)
            return;
        if (cell.Field.Kind == FieldKind.Choice)
        {
            var items = new List<object>();
            foreach (var option in cell.Field.Options)
            {
                var item = new MenuItem { Header = option.Name };
                item.Click += (_, _) => cell.Page.FieldsPart.SetFieldValue(cell.TaskId, cell.Field.Id, option.Id);
                items.Add(item);
            }
            var clear = new MenuItem { Header = "Clear", IsEnabled = cell.HasValue };
            clear.Click += (_, _) => cell.Page.FieldsPart.SetFieldValue(cell.TaskId, cell.Field.Id, "");
            items.Add(new Separator());
            items.Add(clear);
            new ContextMenu { ItemsSource = items }.Open(button);
            return;
        }
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        if (cell.Field.Kind == FieldKind.Date)
        {
            var picker = new Calendar
            {
                SelectedDate = DateOnly.TryParseExact(cell.Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date) ? date.ToDateTime(TimeOnly.MinValue) : null,
            };
            picker.SelectedDatesChanged += (_, _) =>
            {
                flyout.Hide();
                cell.Page.FieldsPart.SetFieldValue(cell.TaskId, cell.Field.Id,
                    picker.SelectedDate is { } d ? DateOnly.FromDateTime(d).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : "");
            };
            flyout.Content = picker;
        }
        else
        {
            // The value in full, not rounded as the cell shows it, and saved only when changed, so 2.125 stays 2.125.
            var typed = cell.Typed;
            var leave = false;
            var box = new TextBox { Text = typed, Width = 200, PlaceholderText = cell.Field.Kind == FieldKind.Number ? "A number, then Enter" : "Type, then Enter" };
            box.KeyDown += (_, k) =>
            {
                if (k.Key is not (Key.Enter or Key.Escape))
                    return;
                k.Handled = true;
                leave = k.Key == Key.Escape;
                flyout.Hide();
            };
            // Enter, or a click anywhere else, keeps what was typed; only Esc doesn't.
            flyout.Closed += (_, _) =>
            {
                if (!leave && (box.Text ?? "") != typed)
                    cell.Page.FieldsPart.SetFieldValue(cell.TaskId, cell.Field.Id, box.Text ?? "");
            };
            flyout.Content = box;
            flyout.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            });
        }
        flyout.ShowAt(button);
    }

    private void FieldEditorLeft(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is FieldEditor editor)
            editor.SaveCommand.Execute(null);
    }

    private void FieldEditorKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (sender as Control)?.DataContext is FieldEditor editor)
        {
            editor.SaveCommand.Execute(null);
            e.Handled = true;
        }
    }

    // My to-dos in My tasks

    private void TodoKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Projects is { } projects)
        {
            projects.MyTodosPart.AddTodoCommand.Execute(null);
            e.Handled = true;
        }
    }

    private static IEnumerable<MenuItem> DueItems(TodoRow row, Control? anchor)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        (string Label, DateOnly? Due)[] choices =
        [
            ("Today", today), ("Tomorrow", today.AddDays(1)), ("Next week", Webignite.Core.Tasks.TaskGroups.NextMonday(today)), ("No date", null),
        ];
        foreach (var (label, due) in choices)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => row.SetDue(due);
            yield return item;
        }
        // Any day at all: the month to pick from, or a date typed.
        if (anchor is null)
            yield break;
        var exact = new MenuItem { Header = "Pick a date..." };
        exact.Click += (_, _) => Controls.DateBox.PickAt(anchor, row.Todo.Due?.ToDateTime(TimeOnly.MinValue),
            day => row.SetDue(day is { } picked ? DateOnly.FromDateTime(picked) : null));
        yield return exact;
    }

    private void TodoDueClicked(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is TodoRow row)
            new ContextMenu { ItemsSource = DueItems(row, sender as Control).ToList() }.Open(sender as Control);
    }

    private void TodoMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not TodoRow row)
            return;
        var due = new MenuItem { Header = "Due", ItemsSource = DueItems(row, sender as Control).ToList() };
        var move = new MenuItem { Header = "Move to a project" };
        foreach (var project in row.Projects)
        {
            var item = new MenuItem { Header = project.Name };
            item.Click += (_, _) => row.MoveInto(project);
            move.Items.Add(item);
        }
        move.IsEnabled = move.Items.Count > 0;
        var about = new MenuItem { Header = "Open what it's about", IsEnabled = row.HasAbout };
        about.Click += (_, _) => row.OpenAboutCommand.Execute(null);
        var details = new MenuItem { Header = "Details, time and reminder" };
        details.Click += (_, _) => row.EditCommand.Execute(null);
        var delete = new MenuItem { Header = "Remove the task" };
        delete.Click += (_, _) => row.DeleteCommand.Execute(null);
        List<object> items = [details, due, move];
        // Given to your partner it reaches their PC and their My tasks (TaskMoving.TodoToPartner).
        if (!row.Todo.Done && row.GiveToName is { } partner)
        {
            var give = new MenuItem { Header = $"Give to {partner}" };
            give.Click += (_, _) => row.GiveToPartner();
            items.Add(give);
            // In both your lists; you tick it, they confirm it, and reminders come until both have.
            var both = new MenuItem { Header = $"Both tick with {partner}" };
            foreach (var (minutes, label) in Webignite.Core.Projects.BothTick.Every)
            {
                var every = new MenuItem { Header = label };
                every.Click += (_, _) => row.BothTick(minutes);
                both.Items.Add(every);
            }
            items.Add(both);
        }
        items.AddRange([about, new Separator(), delete]);
        new ContextMenu { ItemsSource = items }.Open(sender as Control);
        e.Handled = true;
    }

    private ProjectsViewModel? arrowsFor;
    private bool arrowsPending;

    private void LanesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => RedrawArrows();

    // After a zoom, or Today: the day that is to be in the middle of the view, once the columns are laid out.
    private void ShowMiddle(double day) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (Projects is { IsTimeline: true } projects)
            TimelineScroll.Offset = TimelineScroll.Offset.WithX(Math.Max(0, day * projects.TimelinePart.DayWidth - TimelineScroll.Viewport.Width / 2));
    }, Avalonia.Threading.DispatcherPriority.Loaded);

    // One redraw once layout has caught up, however many asked for it meanwhile: making the bars again adds each
    // lane in turn, and each would otherwise draw every arrow again.
    private void RedrawArrows()
    {
        if (arrowsPending)
            return;
        arrowsPending = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            arrowsPending = false;
            DrawTimelineArrows();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    // An arrow from each task's bar to the bars of the tasks waiting on it: out from the end of one, down or up,
    // and into the start of the other, with a small head, as Asana's timeline draws dependencies.
    private void DrawTimelineArrows()
    {
        TimelineArrows.Children.Clear();
        if (Projects is not { IsTimeline: true })
            return;
        var bars = TimelineArrows.Parent is Visual area
            ? area.GetVisualDescendants().OfType<Border>()
                .Where(b => b.Classes.Contains("timelinebar") && b.DataContext is TimelineBarRow && b.IsEffectivelyVisible)
                .Select(b => (Row: (TimelineBarRow)b.DataContext!, Box: b.TranslatePoint(default, TimelineArrows) is { } at ? new Rect(at, b.Bounds.Size) : default))
                .Where(b => b.Box.Width > 0)
                .ToDictionary(b => b.Row.Row.Task.Id, b => b.Box)
            : [];
        foreach (var (id, box) in bars)
        {
            if (Projects.TimelinePart.TimelineLanes.SelectMany(l => l.Bars).FirstOrDefault(b => b.Row.Task.Id == id) is not { } row)
                continue;
            foreach (var blocker in row.Row.Task.BlockedBy)
            {
                if (!bars.TryGetValue(blocker, out var from))
                    continue;
                var (x2, y2) = (box.Left - 2, box.Center.Y);
                // A short bar has its name beside it, so the arrow leaves from underneath rather than through the name.
                var shortBar = Projects.TimelinePart.TimelineLanes.SelectMany(l => l.Bars).FirstOrDefault(b => b.Row.Task.Id == blocker) is { NameBeside: true };
                var line = shortBar && Math.Abs(y2 - from.Center.Y) > from.Height
                    ? FormattableString.Invariant($"M {from.Center.X},{(y2 > from.Center.Y ? from.Bottom : from.Top)} V {y2} H {x2}")
                    : FormattableString.Invariant($"M {from.Right},{from.Center.Y} H {from.Right + 10} V {y2} H {x2}");
                var path = new Avalonia.Controls.Shapes.Path
                {
                    Data = Geometry.Parse(line + FormattableString.Invariant($" M {x2 - 5},{y2 - 4} L {x2},{y2} L {x2 - 5},{y2 + 4}")),
                    StrokeThickness = 1.5,
                    StrokeJoin = PenLineJoin.Round,
                };
                path.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, path.GetResourceObservable("Muted"));
                TimelineArrows.Children.Add(path);
            }
        }
    }

    // The matrix: a click on a card opens the task; dragging it to another box changes its priority.
    private static readonly DataFormat<string> MatrixDrag = DataFormat.CreateInProcessFormat<string>("webignite-matrix-task");
    private PointerPressedEventArgs? matrixPressed;
    private Point matrixPressedAt;
    // What is being dragged, for whichever My day it is dropped on, and the card last pressed.
    private static TaskRow? matrixDragging;
    private TaskRow? matrixPicked;

    private void MatrixCardPressed(object? sender, PointerPressedEventArgs e)
    {
        matrixPressed = null;
        if ((sender as Control)?.DataContext is not TaskRow row || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        matrixPicked = row;
        matrixPressed = e;
        matrixPressedAt = e.GetPosition(this);
        e.Handled = true;
    }

    private void MatrixCardMoved(object? sender, PointerEventArgs e) => DragMatrixCard(e).Forget("Moving a task in the matrix");

    private async Task DragMatrixCard(PointerEventArgs e)
    {
        if (matrixPressed is not { } start || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var moved = e.GetPosition(this) - matrixPressedAt;
        if (Math.Abs(moved.X) < 6 && Math.Abs(moved.Y) < 6)
            return;
        matrixPressed = null;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(MatrixDrag, "task"));
        matrixDragging = matrixPicked;
        try
        {
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Move);
        }
        finally
        {
            matrixDragging = null;
        }
    }

    private void MatrixCardReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Pressed and let go without dragging: open it.
        if (matrixPressed is not null && (sender as Control)?.DataContext is TaskRow row && Projects is { } projects)
            projects.OpenTaskCommand.Execute(row);
        matrixPressed = null;
    }

    private void MatrixDraggedOver(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(MatrixDrag))
            return;
        e.DragEffects = MatrixBoxAt(e) is not null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void MatrixDropped(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(MatrixDrag) || matrixDragging is not { } row || MatrixBoxAt(e) is not { } box || Projects is not { } projects)
            return;
        e.Handled = true;
        projects.MoveToBox(row.Task, box.Box);
        matrixDragging = null;
    }

    private static MatrixBoxRow? MatrixBoxAt(DragEventArgs e) =>
        (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("matrixbox"))?.DataContext as MatrixBoxRow;

    private void PlanDayClicked(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (DataContext is ProjectsViewModel page)
            page.OpenPlanDayCommand.Execute(null);
    }

    // One of today's meetings on My day: opens the diary at its day.
    private void MeetingPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if ((sender as Control)?.DataContext is MyDayMeeting meeting && DataContext is ProjectsViewModel page && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            page.OpenMeeting(meeting);
        }
    }

    // A task waited on, on My day: its title opens the task.
    private void WaitingPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if ((sender as Control)?.DataContext is WaitingRow row && DataContext is ProjectsViewModel page && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            page.OpenTaskById(row.Task.Id);
        }
    }

    // The project's colour and icon pop-up: its "any colour" button is made as it opens and let go as it closes.
    private static Panel? AnyColourHolder(object? sender) =>
        (sender as Flyout)?.Content is Control content
            ? Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(content).OfType<Panel>().FirstOrDefault(p => p.Name == "ProjectAnyColour")
            : null;

    private void ProjectLookOpening(object? sender, EventArgs e)
    {
        if (AnyColourHolder(sender) is not { } holder || DataContext is not ProjectsViewModel page)
            return;
        holder.Children.Clear();
        var button = new ColourButton { Code = page.EditColourCode, ShowAlpha = false, ShowText = false, PickCommand = page.PickColourCommand };
        ToolTip.SetTip(button, "Any colour");
        holder.Children.Add(button);
    }

    private void ProjectLookClosed(object? sender, EventArgs e) => AnyColourHolder(sender)?.Children.Clear();
}
