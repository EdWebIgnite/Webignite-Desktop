# Adding things to Ignis

The recipes for the changes that come up most. Each one names the files to touch and the one that must not be skipped. For how the pieces fit together, see [architecture.md](architecture.md).

## A rule or a calculation

Put it in `src/Webignite.Core`, in the folder for its area (`Documents`, `Finance`, `Clients`, `Mail`, `Web`, `Tools`), as a static method on a small static class or a method on the record it belongs to. Write the test first in `tests/Webignite.Tests`, one file per area (`FinanceTests.cs`, `TimeTests.cs`). Core has no packages and no network, so a rule is a pure function of its inputs and a `DateOnly` or `DateTimeOffset` passed in, never `DateTime.Now`.

View models call the rule and show the result. If a view model starts to contain an `if` about money, dates or statuses, that `if` belongs in Core.

Before writing a new helper, use the one that is there. Each of these is the only copy, and a second one would drift:

| For | Use |
|---|---|
| "1 day", "yesterday", "5 days ago", "Friday", "the 22nd" | `Wording` |
| week start, month start, the tax year | `Dates` |
| a due date in words ("by Friday", "before the 12th", "EOD") | `DueFromText` |
| something every month (a day in the month, months due, pausing) | `MonthlySchedule` |
| comparing or finding a client by name | `ClientDirectory.Key` and `Find` |
| whose email address this is, a client's first address | `ClientMail.For`, `IsOwn` and `First` |
| a website or address turned into its domain | `Web.Domains.Of` |
| picking files, a folder or where to save | `Picker.Files`, `Picker.Folder`, `Picker.Save` (the app's own explorer, never Windows' boxes); a folder to show is `services.Go.Folder` or `Go.ShowFile`, never Explorer |
| showing an amount (R 1 234.56, or £1,234.56 when pounds are picked) | `Money.Show`, in the currency from Settings (`Currencies`) |
| reading an amount someone typed ("1,250", "£1,250.50", "R 1 250.50") | `Money.Parse` |
| formatted writing (a mail, a note): lists, checklists, tables, pictures | `RichDocument`, changed only through `RichEditing`, stored as HTML with `RichHtml` |
| how a quote or invoice was settled, Xero's statuses | `Settlement`, `Settlements`, `XeroStatuses` |
| which mailbox sends invoices or everyday mail | `MailAccounts.ForInvoices` and `ForEveryday` |

Text that is stored, or sent to a client or Xero, is formatted with `CultureInfo.InvariantCulture`. Dates shown on screen in the Desktop project follow the Windows region; don't pin a culture.

## A page on the menus

1. View model: `src/Webignite.Desktop/ViewModels/ThingViewModel.cs`, `partial class ThingViewModel : ViewModelBase`, taking `AppServices` in its constructor. Use `[ObservableProperty]` and `[RelayCommand]` from CommunityToolkit.Mvvm. If it shows data other pages change, implement `IRefreshable`: its `Refresh()` runs whenever the page is opened and when F5 is pressed.
2. View: `src/Webignite.Desktop/Views/ThingView.axaml` with `x:DataType="vm:ThingViewModel"`. Bindings are compiled, so a typo fails the build. Use the existing classes (`h1`, `h2`, `card`, `muted`, `quiet`, `link`) and `EmptyState` for the empty case. Never a literal colour: everything comes from `Styles/Palette.axaml` through `DynamicResource`.
3. Icon: an Iconoir icon (iconoir.com) in `Styles/Icons.axaml`, keyed `Icon.Thing`: add a line to `tools/IconImport/map.txt` and run `tools/IconImport/iconoir.py` with `--update` (how is at the top of the script). Keys keep their names when the picture changes.
4. Name: add `Thing` to the `Page` enum in `Navigator.cs`. Pages are known by this key, never by their title, so the title can change without breaking the jumps to it.
5. Menus (the `nav` array, which the side menu, the ribbon, the dock and More all read, so the page works whichever the person picked in Settings, Menu): one `new Module(Page.Thing, "Thing", () => new ThingViewModel(services), "Thing")` in the `nav` array in `MainViewModel`, under its tab's heading (the groups are the ribbon's tabs, in `ToolCatalogue.TabOrder`), and one `AppEntry` in `ViewModels/ToolCatalogue.cs` so it has a tile on its area's page (Business, Computer or Tools) with a line on what it does. Leave `Starts` off unless it is an everyday page: it then lives on its area's page and the person pins it to the menus if they want it there. The page is built the first time it is opened and let go again after a while unused, so: if it can have something open or typed in it, implement `IHoldsWork` so it is kept while it does; if it starts a timer or subscribes to anything on `AppServices`, implement `IDisposable` and undo that there; and never reach for a page from start-up or from a background job (`Built<T>` in `MainViewModel` finds only the copies that are built). A page can be open more than once, so it keeps its state in itself, never in anything static or on `AppServices`. If what is open in it says more than the page's name (a client, an invoice), implement `ITabTitle` so its tab says so. If something can open over or beside its list (an editor, a detail pane, a section), implement `IGoesBack`: `CanGoBack` while it is open (raise PropertyChanged for it when that changes) and `GoBack` doing what its own Back or Done does, saving what was typed; the back arrow, Esc and the mouse's back button then work on it, within the page only. A page can also be shown in a popped-out window, so its view finds its window with `TopLevel.GetTopLevel(this)`, never by assuming `MainWindow`. `OnSelectedChanged` refreshes any page that is `IRefreshable`.
6. Heavy libraries (PDF, imaging, recording) go in `src/Webignite.Tools`, called from code that only runs when the tool is used, so they are not read from disk at start-up. The screenshot tool fails if they are.
7. Jumping there from another page: `services.Go.To(Page.Thing)`. If other pages need to open a particular thing, add a method to `Navigator` (as `Go.Client(client)` and `Go.Document(stored)` do) rather than a callback on `AppServices`.
8. What the page does (a command, a filter, what shows when) gets a test in `tests/Webignite.Desktop.Tests`: `using var app = new TestApp();` gives services over an empty throwaway database, and the page is made and used inside `Ui.Run(() => ...)`, the screen thread. One test, one thing; it can be run alone. The screenshot tool is for how a screen looks.
9. Screenshot: a `Save("thing")` block in `tools/Snapshot/Program.cs`, then `dotnet run --project tools/Snapshot -- shots` and look at the PNG. For work that finishes off the screen's thread use `Wait(task, "What it was doing")`, never `await` (the headless dispatcher isn't pumped) and never `_ =`. Anything worth checking goes through `Check("What should be true", condition)`: a failed check fails the run, here and in CI, which draws every screen on each pull request and keeps the pictures with the run.

A page that belongs with projects and planning is marked `InPlanner = true`: it then shows in Planner's own list, under the Planner tab. A page that is one of the personal assistant tools is marked `ForPa = true`, so it is hidden until Settings, Look and feel turns the PA tools on; a Settings section that only they use goes in `SettingsViewModel.PaSections`. A page a business may not use belongs to a feature (Settings, Features, shared by the whole workspace): give it `Feature = Feature.Thing` and add the feature to `FeatureCatalogue.All` in Core with its line and assistant tools; parts of other pages that belong to it check `services.Settings.Features.Has(Feature.Thing)`. See [architecture.md](architecture.md), Feature switches. Pages use the whole width of the window, however big the screen; only forms meant for reading and filling in pass `readingWidth: true` (Settings) to keep a comfortable width. Ordinary pages sit in a scroller held by `FitWidth`, so they are measured at the window's width and only scroll sideways below their least width. Pages that fill the window with their own panes (Mail, Calendar) pass `fullBleed: true`. Such a page sits in a sideways scroller that offers it endless width, so star columns, trimmed text and wrapping lists won't fit the window by themselves; so derive the view from `FullBleedView` (as `FilesView` and `PdfView` do) to keep to the width on screen. The sidebar's order, folded groups, hidden state and what has been taken off the menus are the person's (`Core.Layout.Sidebar`, saved under "sidebar"); a page must still open when it is off the menus, as search and links reach it; a new page slots in after the one it follows in the `nav` array, whatever order the person has.

## A small tool in its own window

Small tools (the calculator, QR codes) aren't pages. Add a value to `ToolKind` (`ViewModels/ToolLink.cs`), a view model of its own for its state and commands (`ViewModels/Tools/ThingToolViewModel.cs`; `IDisposable` if it starts work or holds pictures, so closing frees them), a property and a line in `For` and `Dispose` in the `ToolsViewModel` holder, a view of its own (`ThingView.axaml`, `x:DataType="vm:ThingToolViewModel"`), a case in `ToolWindow` for its view, width and title, an `AppEntry` with `Kind: ToolKind.Thing` in `ToolCatalogue.All` (its title, icon, area and the line on its area's page), and `ToolCatalogue.Link(ToolKind.Thing)` in the `nav` array under the Computer or Tools tab. The window is built when clicked and let go when closed; Measure checks that it is. Esc closes it unless the tool used the key first (mark the key handled, as the calculator does while it has a sum to clear). Name a new tool in `ToolCatalogue.AddedLater` too, so it doesn't push itself onto menus people have already arranged.

A tool that needs a web page drawn (and only such a tool) asks `services.NewBrowser()` for an `IWebEngine` once its view is in its window, shows the engine's `View`, and disposes it when the view leaves the window, as `PageCaptureView` and `PageCaptureToolViewModel` do. Never keep one in a field on `AppServices` or start one before the window is open. `NewBrowser()` gives null where there is no WebView2 to use, and the tool then says so. What it asks of the browser's developer tools goes in `Core/Web` as plain JSON with tests (`PageCapture`), so it can be tried without a browser; add the tool to `ToolWindow.Fills` so its window is big and stands on its own, and give the screenshot tool's `StandInBrowser` the answers it needs.

## A shortcut that works from any program

1. Add its name to `GlobalShortcut` and a row to `GlobalShortcuts.All` (`Core/Tools/Screenshots.cs`): a new number for Windows (never reuse one), its names, its usual keys and what Settings says when it is set or off. Add where its keys are kept to `Keys` and `With` there.
2. In the window, say what it does: `OnShortcut(GlobalShortcut.Yours, () => ...)` in the `Wire...` method of the part it belongs to. `MainWindow.Shortcuts.cs` takes the keys, takes them again when Settings changes them and gives them back at close.
3. In Settings, add its box: `KeyDown="ShortcutKeys" Tag="{x:Static tools:GlobalShortcut.Yours}"`, a Turn off button on `ShortcutOffCommand` with the same name as its parameter, a property for the box's text and its line in `SettingsViewModel.ShowShortcut`.

The tests check every shortcut has a row with its own number and keys.

## Panes the person can drag, move and hide

With `Panels` bound, each divider has a small minimise handle for the side pane beside it (the one on its left, unless that is the page's main pane: pass `main:` to `PanelsViewModel`, as Projects does with `"project"`, so the task pane folds back to the right), a minimised pane leaves a slim strip with its name where it was (a click brings it back). The divider's right-click menu hides either pane or puts them back. A pane's own minimise button binds to `Panels[key].MinimiseCommand`; a menu tick binds `IsShown` with `Mode=TwoWay` (a menu item's tick is one-way otherwise, so nothing would happen). Make the page's view model `IHasPanes` so Ctrl+Shift+1 to 4 show and hide its panes. Mail, Clients, Notes and Files are built this way.

Mail is the example. The rules (show, hide but never the last one, move, resize, match a saved layout to the panes the page has now) are in `Core.Layout.Panels`, with tests in `PanelsTests.cs`.

1. In the view model: `Panels = new PanelsViewModel(services.Settings, "thing", [("list", "List"), ("detail", "Detail")])`. The first string is the name the layout is saved under. Any pane can be hidden as long as one stays; a hidden pane leaves a strip with its name to bring it back.
2. In the view: a `<c:PanelGrid Layout="{Binding Panels.Layout}" Panels="{Binding Panels}" Resized="PaneResized">` with each pane as a child carrying `c:PanelGrid.Pane="list"` and `c:PanelGrid.DefaultWidth="380"`. The last visible pane takes what is left. The code-behind passes the drag on: `void PaneResized(string pane, double width) => (DataContext as ThingViewModel)?.Panels.Resized(pane, width);`.
3. A panes button with a `MenuFlyout`: one `MenuItem` per pane (`DataContext="{Binding Panels[list]}"`) holding a "Show" item with `ToggleType="CheckBox"` bound to `IsShown`, and "Move left" and "Move right" bound to `MoveLeftCommand` and `MoveRightCommand`; then "Put the panes back" bound to `Panels.ResetCommand`. Copy the one in `ClientsView.axaml`.

## A drop-down menu made as it opens

Use `c:FreshMenu` with `Filling="…"`, not a `MenuFlyout` filled in `Opening`: a MenuFlyout filled while opening opens as a thin empty line on Windows. A FreshMenu with nothing in it doesn't open at all.

## Rows the person can drag into order

Attach `DragReorder` to the items control with `DragRules`: what can be picked up, where it can land (above or below another item, or into one with `IsInto`), what dropping does (a view model method that changes the record as stored now), and the words on the card. Put the ordering rule in Core with tests, as `Sidebar.MoveTo` and `ProjectLooks.PlaceAt` are. For a list box, set `Click` so a press only picks the row when it wasn't a drag. To take things dragged from another list, add a `DropZone`.

## Words the person can pick and copy

Nothing to do: every `TextBlock` can be picked with the mouse and copied (`TextPick`, watching from `App.Initialize`), so don't use a `SelectableTextBlock` for that. Left out by themselves are the words of buttons, tick boxes, menus, tabs, drop-downs and lists. Two things to say yourself:

- Count clicks on text with `ClickRun`, not `e.ClickCount`, which starts again when the hand moves more than two pixels. The body of a mail (`HtmlPanel`) knows no triple click of its own; `MailCopy.Attach` adds it (`MailParagraph`, through the library's insides, so look at its tests when Avalonia.HtmlRenderer is updated).
- Where a drag moves something, or a Border does a tab's or menu's work, set `c:TextPick.Off="True"` on it. `DragReorder.Attach` does it for its list.
- A button that is a line of a list or a figure rather than a command keeps its click and lets a drag pick its words when its class is in `TextPick.RowButtons`; a list that only shows results, when its class is in `TextPick.ReadingLists`.

## Folding rows on a page

To keep a page calm, put its extra blocks in one card as folding rows rather than a stack of cards (the client page is the example). In the view: `<c:FoldList Sections="{Binding Sections}">` with a `<c:FoldSection Key="mail" Title="Mail" Icon="{StaticResource Icon.Mail}" Summary="{Binding MailSummary}">` per block. In the view model: `Sections = new SectionsViewModel(services.Settings, "page-name", keys, openAtFirst)` and a short summary string for each row, raised when what it sums up changes. Order and what's open are saved per page.

## A widget for My pages

1. Add the kind to `WidgetKind` in `Core/Layout/MyPages.cs`, with its `Label`, `StartSize` and, if it needs more room to be useful, `LeastSize`. If it shows one project or client, add it to `NeedsTarget`; the Add widget menu then asks which. Test the sizes in `MyPagesTests`.
2. Write its body in `ViewModels/Widgets.cs`: a `WidgetBody` that reads what it needs when built and in `Refresh`, keeps anything typed in `Keep`, and lets go of what it follows in `Dispose`. Map the kind to it in `WidgetBody.For`.
3. Give the body a `DataTemplate` in `MyPagesView.axaml`. Keep it to what fits a small card; the full page stays a click away.
4. Add it to the My pages part of the screenshot tool.

## A part of a big page with state of its own

The largest pages are a main view model that holds parts, each a class of its own in a folder named for the page: `ViewModels/Projects`, `ViewModels/Mail` (sending and undo, snooze, the folder and category editors, rules), `ViewModels/Main` (the menu and dock, what sits beside the dock, the welcome screen and setup guide), `ViewModels/Settings` and `ViewModels/Tools`. A part is given the page (`page`, or `main` for the window's own view model), reaches what it shares through it, and the screen binds to it by name: `{Binding SnoozePart.SnoozeDay}`. Something new with its own state and commands goes in a part, new or existing, never as more members on the main class. What only one part needs stays private to it; what the page must reach is `internal`.

## A view of a project with state of its own

Projects is one page with several views of the open project. Which one shows is one setting, `ProjectsViewModel.Tab` (a `ProjectTab`); every `IsX` flag reads it. A view with lists and commands of its own is a part in `ViewModels/Projects` (`ProjectMessagesPart`, `ProjectFilesPart`, `ProjectGalleryPart`, `ProjectMyTodosPart`, `ProjectOverviewPart`, `ProjectTimelinePart` for the timeline and the calendar, `ProjectFieldsPart` for custom fields): it is given the page, reaches the open project through it (`page.open`, `page.Ours(...)`), and the screen binds to it by name, `{Binding MessagesPart.NewMessageText}`. A new view goes the same way, never as more members on `ProjectsViewModel`.

## A small form on a page

Enter saves and Esc cancels: put `c:FormKeys.Enter="{Binding SaveCommand}"` and `c:FormKeys.Escape="{Binding CancelCommand}"` on the panel that holds the form (`Controls/FormKeys.cs`). Only keys pressed inside it count, so leave a button's `IsDefault` and `IsCancel` to pop-ups and dialogs, where the window is the form. A single box that adds something can take `<TextBox.KeyBindings><KeyBinding Gesture="Enter" Command="{Binding AddCommand}" /></TextBox.KeyBindings>` instead. Boxes with `AcceptsReturn` keep Enter for new lines.

## Asking yes or no

A small question before something that can't simply be taken back (voiding, removing, throwing away) is asked in a flyout on the button, as WinUI does, not in a dialog or a pane that opens on the page. Put `c:ConfirmFlyout` on the button instead of a `Command`:

```xml
<Button Content="Remove client"
        c:ConfirmFlyout.Question="Remove this client?"
        c:ConfirmFlyout.Detail="Quotes and invoices stay, and Undo brings the client back."
        c:ConfirmFlyout.Yes="Yes, remove the client"
        c:ConfirmFlyout.Command="{Binding DeleteCommand}" />
```

The question is in bold and the detail in grey under it (leave `Detail` out and whatever follows the question's first question mark becomes the detail). Only the "Yes, ..." button runs the command; Esc, a click anywhere else or the button again closes it and nothing happens. Word the yes as what it does ("Yes, void it in Xero"), as it is the normal primary button: red means a problem, never "this removes something". The view model keeps only the command that does it, with no "asking" flag, so test it through the flyout (`ConfirmFlyoutTests`). A question that needs a form, a choice of more than yes, or a lot of reading (taking a partner out of the workspace, Compose's Keep this as a draft?) stays where it is.

## Something in a pop-up

What a pop-up shows is made when it opens, in code, not written into the view: the dock's group lists (`DockView.axaml.cs`), Overview's Customise (`OverviewView.axaml.cs`), the date box's month. Pages that are on screen at start-up count against the start-up memory limit, and a pop-up nobody has opened should cost nothing. Give the content the pop-ups' look with `Looks.PopUps(content)`, which reads `Styles/DockPop.axaml` the first time one opens.

## A date on a page

Use `<c:DateBox SelectedDate="{Binding Day}" PlaceholderText="Due" />` (`Controls/DateBox.cs`), never Avalonia's own date pickers: it is the one calendar the app has, styled in `Styles/Controls.axaml` (`Button.datebox`, `Button.calday`). `Earliest` and `Latest` stop a day outside them being picked. What is put inside the tag is shown under the month in the pop-up (a task's time and how it repeats), and the pop-up then stays open after a day is picked. The pop-up is built when opened and let go when closed.

## A setting

Settings are records saved as JSON under a name. Add a property to an existing settings record (`DocumentSettings`, `TaskSettings` and `BackupSettings` are in Core; `AppearanceSettings`, which is only about the app, is in `Desktop/Motion.cs`) or make a new record, then expose it on `AppSettings` (reached as `services.Settings`):

```csharp
public ThingSettings Thing
{
    get => store.GetSetting<ThingSettings>("thing") ?? new ThingSettings();
    set => store.SetSetting("thing", value);
}
```

Records are `sealed record` types with `init` properties and sensible defaults, so an older database without the new field reads as the default. Removing or renaming a property is safe too: `StoredJson` skips what it doesn't know. The Settings page (`SettingsViewModel` and `SettingsView.axaml`) has a side menu of sections (`SettingsViewModel.Sections`) and one or more cards per section, each card with `IsVisible="{Binding ShowThing}"`. Add a row to the right card, or a new section: an entry in `Sections`, a `ShowThing` flag in `SettingsViewModel.Sections.cs`, and a card bound to it. A part of Settings with its own state and commands is its own view model in `ViewModels/Settings` (`SettingsFileTagsViewModel`, `SettingsAccountViewModel` and so on), held as a property on `SettingsViewModel` and bound by name: `{Binding FileTags.NewFileTag}`. A new part goes the same way, never as more members on `SettingsViewModel`; if it holds a picture it is `IDisposable` and the page's `Dispose` calls it.

## A table on a page

Every table uses the shared one (`Controls/Table.cs`, `Styles/Tables.axaml`), never a heading band and grid of its own:

```xml
<Border Classes="card" Padding="0" c:Table.Columns="150,*>200,130,=44" c:Table.Key="things">
  <StackPanel>
    <Border Classes="tablehead">
      <c:TableHead>
        <TextBlock Grid.Column="0" Text="Number" />
        <TextBlock Grid.Column="1" Text="Name" />
        <TextBlock Grid.Column="2" Text="Total" HorizontalAlignment="Right" />
      </c:TableHead>
    </Border>
    <ItemsControl ItemsSource="{Binding Rows}"> <!-- VirtualizingStackPanel for a list that can grow long -->
      <ItemsControl.ItemTemplate>
        <DataTemplate x:DataType="vm:ThingRow">
          <Button Classes="trow" Command="..." CommandParameter="{Binding}">
            <c:TableRow>
              <TextBlock Grid.Column="0" Text="{Binding Number}" TextTrimming="CharacterEllipsis" />
              <TextBlock Grid.Column="1" Text="{Binding Name}" TextTrimming="CharacterEllipsis" />
              <TextBlock Grid.Column="2" Classes="amount" Text="{Binding Total}" />
              <c:Icon Grid.Column="3" Classes="chevron" Data="{StaticResource Icon.ChevronRight}" HorizontalAlignment="Right" />
            </c:TableRow>
          </Button>
        </DataTemplate>
      </ItemsControl.ItemTemplate>
    </ItemsControl>
  </StackPanel>
</Border>
```

- Columns (`TableColumns` in Core): a number is pixels, `*` or `2*` a share of the rest, `=` in front a column that keeps its width (a chevron, a remove button: give it the icon's width plus 24), `>90` after it the least it may be dragged to. Cells sit 12 in from their column's edges and in the middle of the row; don't give them margins of their own.
- With a heading and a `Key`, the columns can be dragged wider in the heading, double-clicked to fit and are remembered. A list with no heading can still use `TableRow` for the look and the lined-up cells.
- Rows are `Button.trow` when a click opens something (Down, Up and Enter work on them, `ListKeys`), `Border.trow` otherwise; `.open` marks the row open beside the list. A row on its way out takes `.leaving` as before.
- Money and counts are right-aligned (`Classes="amount"`) under a title with `HorizontalAlignment="Right"`; amounts are formatted with `Money.Show` in the view model as always.
- In a card with a title and boxes 20 in, add `titled` to the card so the first and last cells line up with them; a table set inside a card's padding takes `Margin="-20,0"` so its lines reach the card's edges.
- A title that sorts the rows is a `Button Classes="sorthead"` holding the text and, while it is the sort, a small arrow (`c:Icon`).

## A table in the database

Records are JSON blobs encrypted by the `Vault`; only what the database needs to index is in the clear (ids, kinds, statuses, dates). So:

- A new field on an existing record: add the property to the record. Nothing else.
- A new kind of record: add a `CREATE TABLE IF NOT EXISTS` to the block at the top of `LocalStore`, and a `LocalStore.Thing.cs` partial file built on the helpers in `LocalStore.Rows.cs`: `Put("things", "thing:", id, value)`, `Find<Thing>`, `Remove`, `ReadAll<Thing>` for a list, `ReadKeys`, `Day(date)` for a readable date column, and `InOneGo(() => ...)` when several writes must land together. Tests go in `StoreTests.cs` or a new file. The context string (`"thing:"`) ties the ciphertext to its row, so use the same prefix everywhere for that table.
- Quotes, invoices and clients are read and changed by pages through `services.Documents` and `services.Clients` (`DocumentService`, `ClientService` in `Webignite.Services`, with tests in `ServiceLayerTests.cs`), never on the store directly. A change is applied to the record as stored now: `Documents.Change(id, d => d with { ... })`, `Documents.SaveDraft`, `Clients.Change(id, c => ...)`, `Clients.SaveDetails`. Never `Save(old with { ... })`: it undoes whatever changed meanwhile, such as a payment. Other kinds of record are still read and saved on the store; give them a service the same way if two places start changing them.
- Changing a table that already has data (a new indexed column, a split, fields moved inside a record): bump `LocalStore.SchemaVersion` and add the step to `Upgrade()`, with the step itself in `LocalStore.Upgrades.cs`. It runs once, inside a transaction, on first open, and again on a restored older backup. A database from a newer version stops with `NewerDataException` instead of being misread. Test it the way `DocumentUpgradeTests` does: write the old shape, open, read it back.

Backups copy the whole database, so a new table is in the next backup without any change to `Backups`.

## A check that runs in the background

The pattern is `PaymentWatch` and `XeroBillWatch` in `src/Webignite.Services`: a class that takes what it needs in its constructor (the store, a way to Xero, a settings getter, the network call itself) so a test can hand it fakes, a `Due(now)` that says whether it is time, and a `RunAsync` that returns what it found. `AppServices` owns one of each. `BackgroundJobs` ticks once a minute, asks `Due`, and runs the job `MainViewModel` hands it; the job tells only pages that are built (`Built<T>`), and announcing goes through `services.ShowNote`. Tests go in `ServicesTests.cs` against a fake `HttpMessageHandler` and a fixed clock. Start it with `.Forget("Checking things")`, never `_ =`, so a failure lands in the log. Wrap it in `using (services.Work.Start("Checking things"))` so the spinner shows it is running.

## An assistant tool

Tools live in `src/Webignite.Connector` as `[McpServerTool]` methods on a `[McpServerToolType]` class, calling into `AssistantDocuments`, `AssistantTasks` (Data), `AssistantTools` (Mail), or `AssistantPlanner` and `AssistantBusiness` (Services). The rule for what an assistant may do is in those classes, with tests (`AssistantMailTests`, `AssistantTasksTests`, `AssistantPlannerTests`, `AssistantBusinessTests`), not in the tool method. Assistants read, create and change as Eddie would, and tick things off; they never approve, send or delete. Things are found by id or name (`AssistantLookup` in Core: an exact name, or a part that only one matches) and problems go back as an `ArgumentException` in plain words, which the tool turns into an `McpException`. A write tool goes through the tool class's `Write(server, what, ...)`, which acts as the assistant asking and adds `what` to `AssistantLog`; a rule that replaces writing keeps the old value with a `Field` that `AssistantPutBack` knows, checks sizes with `AssistantLimits` and refuses to empty writing. A rule that changes something calls `AssistantSignal.Touch(store, "area")` (projects, todos, clients, contacts, notes, calendar, time, renewals) so the open app refreshes those pages; `MainViewModel.ShowAssistantChanges` says which pages each area means. Register a new tool class with `.WithTools<ThingTools>()` in `Program.cs`. Nothing may be written to stdout; it is the transport.

The PA tools are the same pattern: `PaTools` (Connector) over `AssistantPa` (Services). What each assistant is told when it connects (what Ignis is, what it may and may not do) is in `Connector/Instructions.cs`, with the person's own name from Settings where it says `{name}`; a new kind of tool gets a line there. What tools say calls the person "the user", never by a name. A new area that `AssistantSignal.Touch` names gets read again by the pages that show it (`MainViewModel.ShowAssistantChanges`).

Tool parameters are typed and named in snake_case, as the assistant sees them. What goes back to it is written with `DocumentJson.Options`, the same snake_case shape.

## A phone screen

The phone app's screens are in `src/Webignite.Phone`, plain .NET, so they build and test on any PC. A screen is a `PhonePage` (`ViewModels/ThingViewModel.cs`) and its view (`Views/ThingView.axaml`), joined by a `DataTemplate` in `Views/ShellView.axaml`; `PhoneShell.Go(page)` puts it on top of the stack and Back takes it off. What only a phone can do (the key store, the QR scanner, opening files) goes through `IPhone`, with a stand-in in the tests (`StandInPhone`). Colours come only from the phone's own `Styles/Palette.axaml`, which has a light and a dark set. Test it in `tests/Webignite.Phone.Tests` and add it to `tools/PhoneSnapshot/Program.cs`. The phone only reads business records from the sync server (`PhoneBusiness.Takes`); it never sends them.

## A sync server endpoint

The server is `src/Webignite.Server`. Put the rule in a service (`AccountService`, `SyncService`, `NumberService` and the rest), the SQL in a `ServerStore.Thing.cs` partial file, and the route in `AccountEndpoints`. The server can't read what the apps sync, so an endpoint never needs to. The app's side goes in `AccountClient` or `SyncService` (Services), with the request and answer records in `Core/Accounts` or `Core/Sync` so both sides share them. Test it in `tests/Webignite.Tests` against the server running in memory (`WebApplicationFactory`, as `SyncServerAccountTests` does), and add it to [sync-server.md](sync-server.md). An older server must not break a newer app: when it answers 404, say the server needs updating rather than failing (as `NumberGiver` does).

## Something that syncs to the other PC

A setting the business shares (terms, price list, brand) needs only its name in `SharedSettings.Names` (Core); `SyncService.Settings.cs` sends and takes it, and the later change wins. A new kind of record needs a kind in `SyncRecords` (Core), its sending and taking in a `SyncService.Thing.cs` part (Services), and a merge that goes field by field so two PCs changing different fields both keep their change (`RecordMerge`, `SharedMerge`). The store's delete for it calls `MarkGone` (as `LocalStore.Money.cs` does), so the other PC deletes it too. Test that two PCs agree in `tests/Webignite.Tests` (`PlannerSyncTests`, `FinanceSyncTests`).

## A colour, a style, an animation

Colours: `Styles/Palette.axaml` for light, and every other `Styles/Palette.*.axaml` (the light and dark palettes, ten files in all), the same keys in all of them (shadows and the mark-up pens included). A card or panel is `Border Classes="card"`, never a Border with its own background, edge and shadow: the class gives it `ShadowCard` and the `CardLine` edge, so it matches every other card; a shadow anywhere else uses one of the four levels (`ShadowFaint`, `ShadowLow`, `ShadowCard`, `ShadowLift`), never a typed one. Long lists (mail, files, task rows) stay flat. Avalonia clips a templated control to its own edge, so a card that fills a view, a `ContentControl`, an `ItemsControl` or a button loses its shadow: give that holder `ClipToBounds="False"` (a new view whose cards reach its edge, and the `ContentControl` that shows it, too), and leave a little room inside a ScrollViewer, which always clips. Styles: `Styles/Controls.axaml` for anything used on more than one page; a table is built as in [A table on a page](#a-table-on-a-page); styles only one page uses can stay in that view. Every class style is a record on every control of the type its last part names, whether it has the class or not, and records are most of what a page holds (My day went from 47.7 to about 37 MB when page-only styles stopped reaching it): a `Button.something` in `Controls.axaml` sits on every button in the app. So a style for one page or one control names a rare type or a name ahead of it, which costs nothing anywhere else: `v|CalendarView Button.day` (or nested under `<Style Selector="v|CalendarView">` as `^ Button.day`), `#ProjectArea Border.boardcard`, `c|SimpleColourPicker Button.pickerdot`, `FlyoutPresenter StackPanel.confirm`; a control made in code can carry its own (`ColourButton` takes `Styles/ColourButton.axaml`, and `Looks.Attach` for the style's part). A class ahead of it (`Border.tabs Button.tab`) doesn't help, as every Border above every button is then tried: give the holder a type of its own instead (`c:TabRow`). Avalonia gives a later style the say over an earlier one, so a style that must win (a heading that never lights up) goes after the general one. Flyouts, menus and tooltips: `Styles/Flyouts.axaml`, with their colours in each palette's "Flyouts" block; a right-click menu line made in code takes its shortcut as `MenuLine.Shortcut`, shown only, so give one only where that key really works. Motion: `Styles/Motion.axaml`, switched by the `motion-full` and `motion-reduced` classes on the window, and `FadeRise` in `Motion.cs` for page transitions. Red means a problem, green means done, nothing else uses them. A style (Settings, Style) changes shape, never colour: its files are in `Styles/Looks/{style}/`, each a list of setters laid over the app's own (`Controls.axaml`) or over one page's (`Mail.axaml`, after the page calls `Looks.Attach(this, "Mail")` in its constructor). Every selector in them starts with `Window.look-airy ` (the style's name), which is what switches the rule off again when another style is picked; a rule without it would stay on in Classic. Small text is sized by name, never by number: `FontSize="{DynamicResource Text12}"` (the names are in `Styles/Sizes.axaml`, for 10 to 13 and the halves between), so a style can make it bigger; body text takes the window's size and headings their class. Don't put a named size on an element whose class also sets one (`label`): the class wins, so give it a class of its own instead, as `label caps` is. A style can only change what a style sets: a size or margin typed on the element itself always wins, so to let styles change it, move it into a class in the page's own styles with the same value (as `Border.folderpane` and `StackPanel.listhead` in `MailView.axaml`), which leaves Classic as it was. Classic must not change: compare the screenshots before and after. The screenshot tool's `SaveLooks("name")` draws a screen in Airy as well, for comparing. To go through a whole style, `WEBIGNITE_SNAPSHOT_STYLE=Airy dotnet run --project tools/Snapshot -- shots-airy` draws every screen in it. The colours offered for text and highlights in a mail are part of what is sent, so they are in `Core/Writing/MailColours`, not the palette; the editor's own paper colours (`PaperText`, `PaperLine` and so on) are in the palette and stay the same in every look.

## A thing that can be colour-coded

Anything the person owns can have a colour of its own; follow the same pattern so it uses the shared list. Keep the colour on the thing's own record as a string (#RRGGBB in the invariant culture; a category name from before still reads), or, when it has no record (like a label or an area), in `ColourCodingSettings` (Core/Layout, setting `colour-coding`, shared) with a `With…` and a `…Colour` rule in `ColourCoding` that falls back to a default. Give it a sensible default from `ColourLibrary.Presets` (or `ColourCoding.PersonDefault`/`CompanyDefault`), and test the default and the change in `ColourCodingTests`. Edit it with a `c:ColourButton` (`Code` the colour, `PickCommand` given the new #RRGGBB), which offers the shared list first; add a group to `SettingsColoursViewModel.Load` as `ColourCodeRow`s, whose Pick and Reset keep at once and offer Undo. On screen use `ColourBrushes` (`Of`, `Soft`, `Ink`, or the `Brush` and `InkOn` converters): one shared brush per colour, so a long list holds a handful. Text on the colour takes `ColourBrushes.Ink`, which is black or white by contrast (`ColourInk`), never a fixed colour. Don't add a control per item to show a colour: set a brush computed in the view model, as `ChipPainter` does for calendar chips. Dark mode keeps the colour picked. Add the thing to the colour line in CLAUDE.md.

## Tabs inside a page

Tabs inside a page are in `Styles/Tabs.axaml`, in two designs: a `c:TabRow` (a Border of its own type, so the tab styles are only tried on buttons inside one) holding a row of `Button Classes="tab"`, each with `Classes.on` bound to whether it is the one showing.

- `c:TabRow Classes="tabs-card"` where the tabs change what fills the page: Money's Month, Reports, Expected and Cards; a project's Overview, List, Board and the rest; Inbox's Activity and Archive; Business's Clients, Quotes and Invoices when they show above the page (the `AreaBar` inside a `tabs-card` border draws the same cards). The tab showing is a small card standing on the hairline, in the page's colour; add `on-surface` to the border when the tabs sit on a white card.
- `c:TabRow Classes="tabs-line"` for a smaller switch inside a card or panel: My day's List and Matrix, a task's Comments and All activity, Settings' Sign in, New account and Join with an invite. Words on a hairline, the one showing bold with a short line under it.

Neither is for a choice of value (Light, Dark, Same as Windows; Bars, Filled, Lines): those stay `segments`. Don't style a tab row of your own in a page; the window's tabs along the top and the ribbon are not these either. Airy's spacing for both is in `Styles/Looks/Airy/Controls.axaml`.

## A mail the person sends

Anything that prepares a mail for the person to read and send (an invoice, a reminder, a statement, a mark-up) goes through `services.Drafts`: pick `InvoiceMailbox` or `EverydayMailbox`, save attachments with `AttachAsync`, and `Open(new MailDraft(...))` with what should happen after it is sent. Nothing is ever sent from code; the person presses Send. Give it plain text; the mail editor adds the mailbox's signature and the person can format it before sending. Formatting that should arrive on its own goes in as the light marks (**bold**, "- " lists) that `RichText.FromText` reads.

## Before the app closes

`MainViewModel.PrepareToCloseAsync` saves whatever is open (quotes and invoices, the open client, the mail being written, typed amounts) and sends a mail still in its undo wait. Something new that holds unsaved work gets a line there.

## A package

Versions are central in `Directory.Packages.props`; a project's `.csproj` names the package with no version. Dependabot opens a PR when a newer version is out. No browser engine (Chromium, Electron, Tauri) may be added. The one exception is WebView2, the copy Windows already has, and only inside the web tools on the terms in [roadmap.md](roadmap.md): started when such a tool opens, shut down when it closes, never at start-up.

## Before a pull request

```
dotnet build Webignite.slnx
dotnet test --solution Webignite.slnx
dotnet run --project tools/Snapshot -- shots
dotnet run --project tools/PhoneSnapshot -- phone-shots   # when a phone screen changed
dotnet run --project tools/Measure -c Release
tools/Dates/run-on-dates.sh Release   # Linux, needs faketime: the tests on the next seven days and the awkward ones
```

Tests on other days (`tools/Dates/run-on-dates.sh`, the "Tests on other days" workflow, also every night) run the tests as if today were each of the next seven days, the ends of months and of the tax year, a leap day and either side of midnight. A test built on the demo data, which is laid out around today, must not assume which day of the week or month today is or which month a spend falls in: set up what it relies on itself, as `MonthEndPageTests` adds the earlier spend it needs. A rule in Core takes the day as a parameter, so its own test picks the day.

Measure fails when start-up time or memory passes `tools/Measure/limits.json`, or when a page or its screen is still in memory after it is let go. A screen that puts a handler on the window (or anything else that outlives it) keeps the window holding the screen; remember what it was put on and take it off when the screen is taken off screen, as `MarkupView` does. A new tool that opens and closes (a viewer, the file explorer) gets the same open-and-let-go check there. Raise a limit only on purpose, in the PR that needs it, saying why.

The house rules that can be checked by reading the source are tests (`HouseRulesTests`): no `async void` or dropped tasks, small text sized by name, colours only in the palettes, no em dashes, Core standing alone and told the time, pages changing documents and clients through the services, heavy libraries only in Tools. A new rule of that kind goes there, with a message that says what to do instead.

Warnings are errors and the .NET code analysers run at "recommended", so the build is the lint. A rule that doesn't fit is switched off in `.editorconfig` with the reason, or for one line with a `#pragma` and a comment saying why. Look at the screenshots for any screen you touched. One PR per feature, branched from `main`.
