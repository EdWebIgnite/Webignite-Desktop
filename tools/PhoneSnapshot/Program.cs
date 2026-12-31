using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Phone;
using Webignite.Phone.ViewModels;
using Webignite.Phone.Views;

// Ignis on the phone, each screen drawn at a phone's size (412 by 860, as most Android phones report) with a
// stand-in phone. No network is used: the mail server is one nothing listens on.
var output = args.Length > 0 ? args[0] : "phone-screens";
if (output != "speed")
    Directory.CreateDirectory(output);
var failures = 0;

AppBuilder.Configure<PhoneApp>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

using var phone = new StandInPhone();
var services = new PhoneServices(phone)
{
    // The update check finds a newer Ignis on "GitHub", so Mailboxes shows its offer; nothing goes out to the internet.
    FetchReleases = _ => Task.FromResult("""[{"tag_name":"phone-43","name":"Ignis 0.1.43","assets":[{"name":"ignis.apk","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-43/ignis.apk"}]}]"""),
};
PhoneLooks.Apply(services);
var shell = new PhoneShell(services);
var window = new Window { Width = 412, Height = 860, Content = new ShellView { DataContext = shell } };
window.Show();

// How long each thing holds up the screen, instead of the pictures.
if (output == "speed")
    return Speed.Run(shell, window, phone) == 0 ? 0 : 1;

shell.Start();
Settle();
Check("Opening, the update check finds the newer Ignis and says so with Get it", shell.HasUpdate && shell.Note?.ActionText == "Get it");
// Put away, so the screens drawn next don't carry it; Mailboxes still offers it.
shell.CloseNoteCommand.Execute(null);
Check("With no mailbox, the phone opens on the welcome screen", shell.Current is WelcomeViewModel);
Save("welcome");

var scan = new ScanMailboxViewModel(shell);
shell.Go(scan);
Save("scan");
var account = Mailbox("eddie@webignite.co.za", "Eddie, Webignite");
var made = MailboxTransfer.Make(account, "pw", DateTimeOffset.Now);
phone.NextScan = made.Payload;
Wait(scan.Scan());
scan.Code = "K7QM-2XP";
Check("Scanned, the screen asks for the code", scan.HasScanned);
Save("scan-code");
shell.Back();

var typed = new TypeMailboxViewModel(shell);
shell.Go(typed);
typed.Address = "eddie@webignite.co.za";
typed.DisplayName = "Eddie, Webignite";
typed.ShowServers = true;
Check("The servers are filled in from the address", typed.ImapHost.Length > 0 && typed.SmtpHost.Length > 0);
Save("type-mailbox");
typed.Address = "thandi@icloud.com";
typed.DisplayName = "Thandi, Karoo Coffee";
Check("An iCloud address gets Apple's servers and says which password Apple wants", typed is { ImapHost: "imap.mail.me.com", SmtpPort: "587", HasHelp: true, PasswordLabel: "App password" });
Save("type-mailbox-apple");
typed.Address = "thandi@outlook.com";
Check("An Outlook address says to add it on the PC, as Microsoft takes no password", typed.Help == Webignite.Core.Mail.MailProviders.MicrosoftOnPhoneHelp && typed.ImapHost == "outlook.office365.com");

var seeded = Seed();
shell.ShowFolder(seeded, "INBOX");
var list = (MailListViewModel)shell.Current!;
while (list.IsBusy)
    Settle();
list.Message = "";
list.MessageIsProblem = false;
Settle();
Check("The inbox lists the mail kept on the phone, newest first", list.Mail.Count == 6 && list.Mail[0].Summary.Uid == 46);
Check("Unread mail is marked", list.Mail.Count(m => m.Unread) == 2);
Save("inbox");
list.ChooseOrderCommand.Execute(null);
Check("The order chip offers newest, oldest, unread first and by sender where the filters were", list.IsSorting && list.SortsNewest);
Save("inbox-order");
list.ChooseOrderCommand.Execute(null);
Settle();

Check("A problem coming up doesn't move the mails under the finger", StaysPut(list));
list.Message = "Couldn't reach mail.webignite.co.za. Check that the phone is online.";
list.MessageIsProblem = true;
Save("inbox-offline");
list.Message = "";
list.MessageIsProblem = false;
Settle();

// A mail swiped part of the way right shows Archive underneath; let go short, it springs back.
var swipeRow = window.GetVisualDescendants().OfType<Webignite.Phone.Controls.SwipeRow>().First();
var grab = swipeRow.TranslatePoint(new Point(60, swipeRow.Bounds.Height / 2), window) ?? default;
window.MouseDown(grab, Avalonia.Input.MouseButton.Left);
for (var step = 1; step <= 6; step++)
    window.MouseMove(new Point(grab.X + step * 20, grab.Y), Avalonia.Input.RawInputModifiers.LeftMouseButton);
Settle();
Check("A mail swiped right shows Archive underneath and moves with the finger",
    swipeRow.IsSwipingRight && swipeRow.Child?.RenderTransform?.Value.M31 > 50);
Save("swipe-archive");
window.MouseMove(new Point(grab.X + 10, grab.Y), Avalonia.Input.RawInputModifiers.LeftMouseButton);
window.MouseUp(new Point(grab.X + 10, grab.Y), Avalonia.Input.MouseButton.Left);
Settle();
Check("Let go short of a third of the way, it springs back and the mail stays", !swipeRow.IsSwipingRight && list.Mail.Count == 6 && shell.Current == list);

// A finger held on a mail picks it; a tap on another's circle, or anywhere on it from then on, picks that too.
var rowAt = window.GetVisualDescendants().OfType<Webignite.Phone.Controls.SwipeRow>().OrderBy(r => r.TranslatePoint(default, window)?.Y).Take(3)
    .Select(r => r.TranslatePoint(new Point(200, r.Bounds.Height / 2), window) ?? default).ToList();
window.MouseDown(rowAt[0], Avalonia.Input.MouseButton.Left);
Rest();
Rest();
window.MouseUp(rowAt[0], Avalonia.Input.MouseButton.Left);
Settle();
Check("A mail held down is picked, not opened", list.IsPicking && list.PickedText == "1 picked" && shell.Current == list);
void Tap(Point at)
{
    window.MouseDown(at, Avalonia.Input.MouseButton.Left);
    window.MouseUp(at, Avalonia.Input.MouseButton.Left);
    Settle();
}
Tap(rowAt[2]);
Check("While picking, a tap picks", list.PickedText == "2 picked" && shell.Current == list);
Save("inbox-picking");
Tap(rowAt[0]);
Tap(rowAt[2]);
Check("Letting go of the last one ends it", !list.IsPicking);
Tap(new Point(30, rowAt[1].Y));
Check("A tap on a mail's circle picks it", list.PickedText == "1 picked" && shell.Current == list);
shell.Back();
Settle();
Check("Back ends the picking and stays on the list", !list.IsPicking && shell.Current == list);

// The movement: screens slide and rows settle, and once still it looks the same as without it, however fast it's tapped.
void Shift(double by) =>
    window.GetVisualDescendants().OfType<Webignite.Phone.Controls.MailRows>().First().RenderTransform = new Avalonia.Media.TranslateTransform(0, by);
byte[] Picture()
{
    Settle();
    return Now();
}
byte[] Now()
{
    using var frame = window.CaptureRenderedFrame()!;
    var dots = new byte[frame.PixelSize.Width * frame.PixelSize.Height * 4];
    using var held = frame.Lock();
    System.Runtime.InteropServices.Marshal.Copy(held.Address, dots, 0, Math.Min(dots.Length, held.RowBytes * held.Size.Height));
    return dots;
}
// Block by block, as a curved edge smoothed a hair differently is no difference anyone sees; a letter out of place is.
bool Same(byte[] one, byte[] other)
{
    const int block = 6;
    var wide = (int)window.ClientSize.Width * 4;
    for (var top = 0; top + block * wide <= one.Length; top += block * wide)
        for (var left = 0; left + block * 4 <= wide; left += block * 4)
        {
            var (first, second) = (0, 0);
            for (var line = 0; line < block; line++)
                for (var dot = 0; dot < block * 4; dot++)
                {
                    first += one[top + line * wide + left + dot];
                    second += other[top + line * wide + left + dot];
                }
            if (Math.Abs(first - second) > 8 * block * block * 4)
                return false;
        }
    return one.Length == other.Length;
}
// While one screen takes the place of another, the one before has faded before the next shows: never one seen through
// the other. Looked for where only one of the two has writing, with room for the little they slide: there is never
// writing in both kinds of place at once.
bool OneAtATime(Action change)
{
    const int block = 12, slide = 36, bar = 64;
    var (wide, high) = ((int)window.ClientSize.Width, (int)window.ClientSize.Height);
    var (across, down) = (wide / block, (high - bar) / block);
    // The writing in each block: the dots clearly darker than any background.
    int[] Ink(byte[] dots)
    {
        var ink = new int[across * down];
        for (var y = bar; y < bar + down * block; y++)
            for (var x = 0; x < across * block; x++)
            {
                var at = (y * wide + x) * 4;
                if (dots[at] + dots[at + 1] + dots[at + 2] < 600)
                    ink[(y - bar) / block * across + x / block]++;
            }
        return ink;
    }
    // The blocks where one has writing and the other has none, also not a slide's width to either side.
    List<int> Only(int[] one, int[] other)
    {
        List<int> only = [];
        for (var b = 0; b < one.Length; b++)
            if (one[b] >= 6 && Enumerable.Range(-slide / block, 2 * (slide / block) + 1)
                    .All(by => b % across + by < 0 || b % across + by >= across || other[b + by] == 0))
                only.Add(b);
        return only;
    }
    var before = Ink(Picture());
    change();
    List<int[]> between = [];
    var since = System.Diagnostics.Stopwatch.StartNew();
    while (since.ElapsedMilliseconds < 500)
    {
        var running = new DispatcherFrame();
        using var enough = new Timer(_ => running.Continue = false, null, 15, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(running);
        between.Add(Ink(Now()));
    }
    Rest();
    var after = Ink(Picture());
    var (old, next) = (Only(before, after), Only(after, before));
    if (old.Sum(b => before[b]) < 300 || next.Sum(b => after[b]) < 300)
    {
        Console.WriteLine("     Too little writing that only one of the two screens has, to tell them apart");
        return false;
    }
    var both = between.Select(ink => Math.Min(old.Sum(b => ink[b]), next.Sum(b => ink[b]))).Max();
    if (both > 30)
        Console.WriteLine($"     {both} dots of both screens' writing in one picture, of {between.Count}");
    return both <= 30;
}
void Rest()
{
    // Longer than any of the movements takes. Run as an app runs, timers too, which RunJobs alone leaves out: the frames
    // the movements ask for come from one.
    for (var part = 0; part < 4; part++)
    {
        var running = new DispatcherFrame();
        using var enough = new Timer(_ => running.Continue = false, null, 100, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(running);
        Now();
    }
}
var still = Picture();
Shift(1);
Check("(These pictures notice a list that is one dot out of place)", !Same(Picture(), still));
Shift(0);
Check("(And that it's back)", Same(Picture(), still));
list.OpenCommand.Execute(list.Mail[3]);
Settle();
var openStill = Picture();
shell.Back();
Settle();
Webignite.Phone.Controls.Motion.On = true;
// Looked at a moment after the tap; tried again when a busy PC took longer over one picture than the whole change lasts.
var movedIn = false;
for (var attempt = 0; attempt < 4 && !movedIn; attempt++)
{
    if (attempt > 0)
    {
        shell.Back();
        Rest();
    }
    list.OpenCommand.Execute(list.Mail[3]);
    Dispatcher.UIThread.RunJobs();
    Now();
    Thread.Sleep(30);
    movedIn = !Same(Now(), openStill);
    Rest();
}
Check("A mail opened comes in over a moment, not at once", movedIn);
Check("Once it lies still it looks the same as without the movement", Same(Picture(), openStill));
shell.Back();
Rest();
Check("Going back ends on the list as it was", Same(Picture(), still));
Check("A mail opening is never seen through the list it came from", OneAtATime(() => list.OpenCommand.Execute(list.Mail[3])));
Check("Nor the list through the mail on the way back", OneAtATime(() => shell.Back()));
Check("Mailboxes come in the same way", OneAtATime(() => shell.OpenMailboxesCommand.Execute(null)));
Check("And go the same way", OneAtATime(() => shell.Back()) && Same(Picture(), still));
for (var turn = 0; turn < 6; turn++)
{
    list.OpenCommand.Execute(list.Mail[3]);
    Dispatcher.UIThread.RunJobs();
    Now();
    shell.Back();
    if (turn % 2 == 0)
        Now();
}
Rest();
var host = window.GetVisualDescendants().OfType<Webignite.Phone.Controls.PageHost>().First();
Check("Opened and closed faster than it moves, it still ends on the list, and every closed screen is let go of",
    Same(Picture(), still) && host.Children.Count == host.Kept && host.Children.Count(c => c.IsVisible) == 1);
var buzzes = 0;
Webignite.Phone.Controls.Motion.Buzz = () => buzzes++;
swipeRow = window.GetVisualDescendants().OfType<Webignite.Phone.Controls.SwipeRow>().First();
window.MouseDown(grab, Avalonia.Input.MouseButton.Left);
for (var step = 1; step <= 5; step++)
    window.MouseMove(new Point(grab.X + step * 20, grab.Y), Avalonia.Input.RawInputModifiers.LeftMouseButton);
// Counted as it moves, as a busy PC can take longer over one frame than the whole slide back lasts.
var slid = 0;
void Moves(object? sender, AvaloniaPropertyChangedEventArgs e)
{
    if (e.Property == Visual.RenderTransformProperty && e.NewValue is not null)
        slid++;
}
swipeRow.Child!.PropertyChanged += Moves;
// The finger comes to rest before it lets go; let go on the move, it would be a flick.
Thread.Sleep(200);
window.MouseUp(new Point(grab.X + 100, grab.Y), Avalonia.Input.MouseButton.Left);
Rest();
swipeRow.Child!.PropertyChanged -= Moves;
Check("Let go short, the row slides back rather than jumping", slid > 0 && buzzes == 0);
Check("And ends where it was, with the mail still there", Same(Picture(), still) && list.Mail.Count == 6);
window.MouseDown(grab, Avalonia.Input.MouseButton.Left);
for (var step = 1; step <= 10; step++)
    window.MouseMove(new Point(grab.X + step * 20, grab.Y), Avalonia.Input.RawInputModifiers.LeftMouseButton);
Check("Far enough to act, the phone buzzes once", buzzes == 1);
for (var step = 9; step >= 1; step--)
    window.MouseMove(new Point(grab.X + step * 20, grab.Y), Avalonia.Input.RawInputModifiers.LeftMouseButton);
window.MouseUp(new Point(grab.X + 20, grab.Y), Avalonia.Input.MouseButton.Left);
Rest();
Check("Back under the finger before letting go, nothing happens to the mail", Same(Picture(), still) && list.Mail.Count == 6);
// A quick flick, as most people swipe: not far, but let go on the move. What it would do is only counted here.
var flicked = 0;
swipeRow.SwipedRight = new CommunityToolkit.Mvvm.Input.RelayCommand<object?>(_ => flicked++);
window.MouseDown(grab, Avalonia.Input.MouseButton.Left);
for (var step = 1; step <= 4; step++)
{
    Thread.Sleep(12);
    // A thumb's arc: it drifts down as it goes across.
    window.MouseMove(new Point(grab.X + step * 18, grab.Y + step * 6), Avalonia.Input.RawInputModifiers.LeftMouseButton);
}
window.MouseUp(new Point(grab.X + 72, grab.Y + 24), Avalonia.Input.MouseButton.Left);
Rest();
swipeRow.SwipedRight = list.SwipedRightCommand;
Check("A quick flick along a thumb's arc does it too, without going a third of the way", flicked == 1 && buzzes == 2);
Check("And the row is back in its place for the next mail", Same(Picture(), still));
Webignite.Phone.Controls.Motion.Buzz = null;
// With a finger, not a mouse: the list's own scrolling and pull-down listen to a finger too, and take it for
// themselves once it has gone a few dots up or down. A thumb goes across in an arc, so a swipe has to keep it.
foreach (var (drift, way) in new[] { (9.0, "down"), (-9.0, "up") })
{
    var swiped = 0;
    swipeRow = window.GetVisualDescendants().OfType<Webignite.Phone.Controls.SwipeRow>().First();
    swipeRow.SwipedRight = new CommunityToolkit.Mvvm.Input.RelayCommand<object?>(_ => swiped++);
    var finger = window.TouchBegin(grab);
    var furthest = 0.0;
    for (var step = 1; step <= 8; step++)
    {
        Thread.Sleep(12);
        window.TouchMove(finger, new Point(grab.X + step * 20, grab.Y + step * drift));
        furthest = Math.Max(furthest, swipeRow.Child?.RenderTransform?.Value.M31 ?? 0);
    }
    Thread.Sleep(200);
    window.TouchEnd(finger, new Point(grab.X + 160, grab.Y + 8 * drift));
    Rest();
    swipeRow.SwipedRight = list.SwipedRightCommand;
    Check($"A finger swiping a mail while drifting {way} keeps the mail, and the list doesn't take it", swiped == 1 && furthest > 120);
}
Check("And the list is where it was", Same(Picture(), still));
Webignite.Phone.Controls.Motion.On = false;

shell.Go(new PickTimeViewModel(shell, "Snooze until", "Snooze until then", _ => { }));
Settle();
Check("Snooze offers the quick times", ((PickTimeViewModel)shell.Current!).Choices.Count >= 2);
Save("snooze");
shell.Back();
var saved = new SavedRepliesViewModel(shell, "", _ => { });
shell.Go(saved);
(saved.Name, saved.Text) = ("Payment received", "Hi {name}, thanks, your payment came in. Have a good day.");
saved.AddCommand.Execute(null);
(saved.Name, saved.Text) = ("Quote on its way", "Hi {name}, I'll have your quote ready by tomorrow afternoon.");
saved.AddCommand.Execute(null);
Settle();
Check("Saved replies keeps the words written often", saved.Replies.Count == 2);
Save("saved-replies");
shell.Back();
Settle();

shell.OpenMailboxesCommand.Execute(null);
Settle();
Check("Mailboxes lists both mailboxes", shell.Current is MailboxesViewModel { Mailboxes.Count: 2 });
Check("Mailboxes offers the newer Ignis the update check found, and says which Ignis this is",
    shell.Current is MailboxesViewModel { HasUpdate: true, Version: "Ignis 0.1.42" });
Save("mailboxes");
var settings = new SettingsViewModel(shell);
shell.Go(settings);
Settle();
Check("Settings lists each mailbox with its notifications on, and which Ignis this is",
    settings.Mailboxes.Count == 2 && settings.Mailboxes.All(m => m.Tells) && settings.Version == "Ignis 0.1.42");
Save("settings");
Check("Settings offers signing in from the PC while the phone isn't signed in", !settings.IsSignedIn);
settings.SignInFromPcCommand.Execute(null);
Settle();
Check("Sign in from the PC asks for the PC's code", shell.Current is ScanSignInViewModel);
Save("sign-in-from-pc");
shell.Back();
Settle();

// Dark, as a phone set to dark mode shows it: the Settings choice, the inbox and Mailboxes.
settings.LooksDark = true;
Settle();
Check("Always dark is picked and kept", PhoneLooks.Get(shell.Services) == PhoneLook.Dark
    && Application.Current!.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark);
Save("settings-dark");
settings.LooksLight = true;
Settle();

// The looks: each colour set and each style, picked in Settings, put on the screen at once and kept.
foreach (var choice in settings.Colours)
{
    settings.PickColoursCommand.Execute(choice);
    Settle();
    Check($"{choice.Name}: picked, marked and kept", PhoneLooks.Colours(shell.Services) == choice.Colours && settings.Colours.Single(c => c.IsPicked).Colours == choice.Colours);
}
foreach (var style in Enum.GetValues<PhoneStyle>())
{
    settings.PickStyleCommand.Execute(style);
    Settle();
    Check($"{style}: picked and kept", PhoneLooks.Style(shell.Services) == style);
    if (window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(v => v.IsEffectivelyVisible && v.Extent.Height > v.Viewport.Height) is { } page)
        page.ScrollToEnd();
    Settle();
    Save("settings-looks-" + style.ToString().ToLowerInvariant());
}
settings.PickStyleCommand.Execute(PhoneStyle.Bright);
settings.PickColoursCommand.Execute(settings.Colours[0]);
Settle();
shell.Back();

var mailboxesPage = (MailboxesViewModel)shell.Current!;
Check("With two mailboxes, Mailboxes starts with All inboxes", mailboxesPage.HasAllInboxes);
mailboxesPage.OpenAllInboxesCommand.Execute(null);
var all = (MailListViewModel)shell.Current!;
Settle();
// An empty list offers Check again, which the list lies over: a tap has to reach it.
all.ShowOnlyCommand.Execute(MailFilter.Important);
Settle();
// A tap goes by what was last drawn.
window.CaptureRenderedFrame()?.Dispose();
var again = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.Content as string == "Check again");
Check("An empty list's Check again takes a tap", again?.TranslatePoint(new Point(again.Bounds.Width / 2, again.Bounds.Height / 2), window) is { } spot
    && window.InputHitTest(spot) is Visual hit && (hit == again || hit.GetVisualAncestors().Contains(again)));
all.ShowOnlyCommand.Execute(MailFilter.All);
Settle();
while (all.IsBusy)
    Settle();
all.Message = "";
all.MessageIsProblem = false;
Settle();
Check("All inboxes lists both mailboxes' mail together, each saying which mailbox",
    all.IsAllInboxes && all.Mail.Select(m => m.FolderName).Distinct().Count() == 2);
Save("all-inboxes");
settings.LooksDark = true;
Save("all-inboxes-dark");
settings.LooksLight = true;

// Sent names who each mail went to: every one of them is from the person themselves.
shell.Services.Store.SaveMailSummaries([new MailSummary
{
    AccountId = seeded.Id, Folder = "Sent", Uid = 3, Date = DateTimeOffset.Now.AddHours(-5), From = new MailPerson("Eddie, Webignite", seeded.Address),
    To = [new MailPerson("Lucy Fairfield", "lucy@fairfieldphysio.co.za")], Cc = [new MailPerson("Fairfield Physio", "admin@fairfieldphysio.co.za")],
    Subject = "Re: Bookings page", Preview = "Hi Lucy, the Saturday slots will be on the bookings page by Friday.", Seen = true,
}]);
shell.ShowFolder(seeded, "Sent");
var sentList = (MailListViewModel)shell.Current!;
while (sentList.IsBusy)
    Settle();
sentList.Message = "";
sentList.MessageIsProblem = false;
Settle();
Check("Sent names who each mail went to, not the person themselves on every row", sentList.Mail is [{ From: "To Lucy Fairfield and 1 more", Face: "Lucy Fairfield" }]);
Save("sent");

shell.ShowFolder(seeded, "INBOX");
list = (MailListViewModel)shell.Current!;
while (list.IsBusy)
    Settle();
list.Message = "";
list.MessageIsProblem = false;

list.OpenCommand.Execute(list.Mail.First(m => m.Summary.Uid == 45));
var reader = (ReaderViewModel)shell.Current!;
while (reader.IsBusy || reader.Html is null)
    Settle();
Check("The mail opens from what the phone keeps", reader.Html.Contains("contact page", StringComparison.Ordinal));
Check("Its attachment is listed", reader.Attachments.Count == 1);
Save("reader");
settings.LooksDark = true;
Save("reader-dark");
settings.LooksAsThePhone = true;
Settle();

reader.ToggleMoreCommand.Execute(null);
Check("More offers move, mark unread and flag", reader.ShowsMore);
Save("reader-more");
reader.ToggleMoreCommand.Execute(null);

reader.PickFolderCommand.Execute(null);
Settle();
Check("Move to lists the other folders, Drafts left out", shell.Current is MovePickerViewModel picker
    && picker.Folders.All(f => f.Folder.Role != FolderRole.Drafts) && picker.Folders.All(f => f.Folder.Path != "INBOX"));
Save("move-to");
shell.Back();

Wait(reader.ReplyCommand.ExecuteAsync(null));
Settle();
var reply = (ComposeViewModel)shell.Current!;
Check("Reply goes to the sender, with Re: on the subject", reply.To.Contains("leah@greenway.co.za", StringComparison.Ordinal)
    && reply.Subject == "Re: Contact form broken");
Check("Reply carries the mail being answered under it", reply.Quoted?.Contains("contact page", StringComparison.Ordinal) == true);
Save("reply");
reply.ConfirmThrowAwayCommand.Execute(null);
Settle();
shell.Back();
shell.CloseNoteCommand.Execute(null);

// A reply Claude saved in Drafts opens on the phone ready to change, saying who drafted it.
{
    var leah = shell.Services.Store.GetMailBody(seeded.Id, "INBOX", 45)!;
    var drafted = Webignite.Mail.MailComposer.Reply(leah, seeded, [seeded.Address], all: false) with
    {
        Body = "Hi Leah,\n\nThanks for letting me know. I'm looking at the form now and will let you know once it's sending again.",
    };
    var message = Webignite.Mail.MailComposer.Build(drafted, seeded);
    message.Headers.Add(Webignite.Mail.MailComposer.DraftedByHeader, "Claude");
    var bytes = Webignite.Mail.MailComposer.ToBytes(message);
    var opened = new ComposeViewModel(shell, seeded, Webignite.Mail.MailComposer.FromDraft(bytes, seeded, 12), source: bytes);
    shell.Go(opened);
    Settle();
    Check("A draft Claude saved opens on the phone saying who drafted it, threaded to the mail it answers",
        opened is { HasDraftedBy: true, Title: "Draft" } && opened.Body.StartsWith("Hi Leah", StringComparison.Ordinal) && opened.Quoted is not null);
    Save("assistant-draft");
    shell.Back();
    shell.CloseNoteCommand.Execute(null);
}

// A mail with a dozen photos still has room for its words: three files show and the rest scroll.
{
    var photos = new StringBuilder("From: Pieter <pieter@bramleybuilders.co.za>\r\nTo: Eddie <eddie@webignite.co.za>\r\nSubject: Photos for the new site\r\n" +
        "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"b\"\r\n\r\n--b\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n" +
        "Hi Eddie,\r\n\r\nHere are the photos from the Sandton job. Use whichever suit the new site.\r\n\r\nPieter\r\n");
    for (var i = 1; i <= 12; i++)
        photos.Append(System.Globalization.CultureInfo.InvariantCulture, $"--b\r\nContent-Type: image/jpeg; name=\"sandton-{i}.jpg\"\r\nContent-Disposition: attachment; filename=\"sandton-{i}.jpg\"\r\n")
            .Append("Content-Transfer-Encoding: base64\r\n\r\n").Append(Convert.ToBase64String(new byte[1800])).Append("\r\n");
    shell.Services.Store.SaveMailBody(seeded.Id, "INBOX", 42, Encoding.UTF8.GetBytes(photos.Append("--b--\r\n").ToString()));
    list.OpenCommand.Execute(list.Mail.First(m => m.Summary.Uid == 42));
    var many = (ReaderViewModel)shell.Current!;
    while (many.IsBusy || many.Html is null)
        Settle();
    Settle();
    var words = window.GetVisualDescendants().OfType<Webignite.Phone.Controls.MailBodyHost>().First(c => c.IsEffectivelyVisible);
    Check("A mail with twelve files keeps most of the screen for its words, and the files scroll", many.Attachments.Count == 12 && words.Bounds.Height > 300);
    Save("reader-many-files");
    shell.Back();
    Settle();
}

list.WriteCommand.Execute(null);
Settle();
var write = (ComposeViewModel)shell.Current!;
for (var i = 0; i < 200 && write.Suggestions.Count == 0; i++)
{
    write.To = "";
    write.To = "l";
    Settle();
}
Check("Typing in To suggests people from the mail on the phone", write.Suggestions.Any(c => c.Address == "lucy@fairfieldphysio.co.za"));
Check("A new mail can come from either mailbox", write.CanPickFrom);
Save("write");
write.PickSuggestionCommand.Execute(write.Suggestions.First(c => c.Address == "lucy@fairfieldphysio.co.za"));
write.Subject = "Saturday slots";
write.Body = "Hi Lucy, the Saturday slots are on the bookings page now." + write.Body;
write.ShowCopiesCommand.Execute(null);
write.Files.Add(new ComposeFile("bookings-page.png", 182_000, null, new byte[10]));
Save("write-filled");
write.ThrowAwayCommand.Execute(null);
Save("write-throw-away");
write.ConfirmThrowAwayCommand.Execute(null);
Settle();
Check("Throwing away a new mail goes back to the list and says so", shell.Current == list && shell.Note?.Text == "Thrown away.");

shell.Tell("Moved to Trash", actionText: "Undo", action: () => Task.CompletedTask);
Save("note-undo");
shell.CloseNoteCommand.Execute(null);

list.Search = "invoice";
for (var i = 0; i < 200 && list.Mail.Count != 1; i++)
    Settle();
Check("Search finds mail on the phone by its subject and says the folder", list.IsSearching && list.Mail.Count == 1 && list.Mail[0].ShowsFolder);
Save("search");
list.Search = "";
Settle();

// Signed in to the workspace: clients, quotes and invoices from the PC, with the tabs along the bottom. The sign-in is a
// stand-in (no server here), and what came over is put on the phone as a sync would.
phone.Secrets.Write("webignite-sync-refresh", "stand-in");
services.Store.SetSetting("sync", new Webignite.Services.SyncState { LastSynced = DateTimeOffset.UtcNow, Me = "me" });
SeedBusiness();
shell.SignInChanged();
shell.Home();
Settle();
Check("Signed in, Mail, My day, Calendar, Clients and Billing show along the bottom", shell.ShowsTabs && shell.OnMail);
Save("inbox-signed-in");
// The inbox in each colour set, light and dark.
foreach (var look in (PhoneLook[])[PhoneLook.Light, PhoneLook.Dark])
{
    PhoneLooks.Apply(look);
    foreach (var colours in Enum.GetValues<PhoneColours>())
    {
        PhoneLooks.Apply(colours);
        Save($"colours-{colours}-{look}".ToLowerInvariant());
    }
}
PhoneLooks.Apply(shell.Services);
Settle();
shell.ShowClientsCommand.Execute(null);
Settle();
var clientsPage = (ClientsViewModel)shell.Current!;
Check("Clients lists every client A to Z with what's owed", clientsPage.Clients.Count == 5 && clientsPage.Clients.Count(c => c.IsOwing) == 2);
Save("clients");
Check("A problem coming up doesn't move the clients either", StaysPut(clientsPage));
clientsPage.OpenCommand.Execute(clientsPage.Clients.First(c => c.Name == "Kendal Coffee Roasters"));
Settle();
var clientPage = (ClientViewModel)shell.Current!;
Check("A client's page has Call and Mail, their people, and their quotes and invoices",
    clientPage.HasPhone && clientPage.HasEmail && clientPage.People.Count == 2 && clientPage.Documents.Count == 3);
Save("client");
clientPage.OpenDocumentCommand.Execute(clientPage.Documents.First(d => d.Number == "INV-0112"));
Settle();
var invoicePage = (DocumentViewModel)shell.Current!;
Check("An invoice shows where it stands, its lines and its total", invoicePage.IsOverdue && invoicePage.Lines.Count == 3);
Save("invoice");
shell.ShowMyDayCommand.Execute(null);
Settle();
var myDayPage = (MyDayViewModel)shell.Current!;
Check("My day shows today's calendar, then my tasks from the PC by when they're due, overdue first",
    myDayPage.Today.Count == 4 && myDayPage.Groups.Count >= 3 && myDayPage.Groups[0].Title == "Overdue" && myDayPage.Headline.Contains("overdue", StringComparison.Ordinal));
Save("myday");
Check("A problem coming up doesn't move the tasks either", StaysPut(myDayPage));
myDayPage.OpenCommand.Execute(myDayPage.Groups[0].Rows[0]);
Settle();
var taskPage = (TaskViewModel)shell.Current!;
Check("A task shows when it's due, who it waits on, its notes and its client", taskPage.IsOverdue && taskPage.HasWaiting && taskPage.HasNotes && taskPage.HasClient);
Save("task");
taskPage.EditCommand.Execute(null);
Settle();
Check("A task can be changed: its name, day, time and priority, with a note to add", shell.Current is TaskEditViewModel { CanBeHigh: true, HasDay: true } changing && changing.Name == taskPage.Name);
Save("task-edit");
shell.Back();
shell.Back();
Settle();
myDayPage.AddCommand.Execute(null);
((TaskEditViewModel)shell.Current!).Name = "Phone Lucy about the photos tomorrow 10:00";
Settle();
Check("A new task reads its day and time from what's typed", ((TaskEditViewModel)shell.Current!).Understood.StartsWith("Due tomorrow at", StringComparison.Ordinal));
Save("task-new");
shell.Back();
Settle();
Check("Back from a half-typed task asks first", shell.Current is TaskEditViewModel { AskingToLeave: true });
Save("task-new-leave");
shell.Back();
Settle();
var ticked = myDayPage.Groups[0].Rows[0].Title;
myDayPage.TickCommand.Execute(myDayPage.Groups[0].Rows[0]);
Settle();
Check("Ticked off, a task goes from the list at once, with Undo", myDayPage.Groups.All(g => g.Rows.All(r => r.Title != ticked)) && shell.Note is { HasAction: true });
Save("myday-ticked");
shell.Note!.ActCommand.Execute(null);
Settle();
Check("Undo puts it back", myDayPage.Groups[0].Rows.Any(r => r.Title == ticked) && shell.Services.Queue.Waiting().Count == 0);
shell.ShowCalendarCommand.Execute(null);
Settle();
var calendarPage = (CalendarViewModel)shell.Current!;
calendarPage.ShowMonthCommand.Execute(null);
Check("Calendar opens on the month, today picked, busy days marked and today's entries underneath",
    calendarPage.IsMonth && !calendarPage.IsLocked && calendarPage.MonthCells.Count % 7 == 0 && calendarPage.MonthCells.Single(c => c.IsPicked).IsToday
    && calendarPage.MonthCells.Count(c => c.HasEntries) >= 3 && calendarPage.PickedTitle == "Today" && calendarPage.PickedEntries.Count == 4);
Save("calendar");
Check("A problem coming up doesn't move the calendar either", StaysPut(calendarPage));
Check("The month goes back to last month, which came over too", calendarPage.CanGoBack);
// A finger across the month turns it, drifting up or down as a thumb does; the page's own scrolling and pull-down
// would otherwise take the finger and nothing would turn.
var thisMonth = calendarPage.Heading;
var across = new Point(window.ClientSize.Width / 2 + 90, 330);
foreach (var (step, drift, back) in new[] { (-22.0, 7.0, false), (22.0, -7.0, true) })
{
    var thumb = window.TouchBegin(across);
    for (var i = 1; i <= 8; i++)
    {
        Thread.Sleep(10);
        window.TouchMove(thumb, new Point(across.X + i * step, across.Y + i * drift));
    }
    window.TouchEnd(thumb, new Point(across.X + 8 * step, across.Y + 8 * drift));
    Settle();
    if (back)
        Check("And a finger swiping the other way turns it back", calendarPage.Heading == thisMonth);
    else
        Check("A finger swiping across the month turns to the next one", calendarPage.Heading != thisMonth);
}
Check("With the day that was picked still open under it", calendarPage.IsMonth && shell.Current == calendarPage);
calendarPage.ShowWeekCommand.Execute(null);
Settle();
Check("The week shows seven days across with the picked day's entries underneath", calendarPage.IsWeek && calendarPage.WeekCells.Count == 7 && calendarPage.PickedEntries.Count == 4);
Save("calendar-week");
calendarPage.ShowDayCommand.Execute(null);
Settle();
Check("The day shows its hours, all-day entries above, and the entries that share time side by side",
    calendarPage.IsDay && calendarPage.HourLines.Count >= 10 && calendarPage.Blocks.Count == 4 && calendarPage.Blocks.Count(b => b.Lanes == 2) == 2);
Save("calendar-day");
// A slow finger scrolls the day: small movements, at a slant, as a thumb goes.
var dayScroll = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller" && s.IsEffectivelyVisible);
var slowly = window.TouchBegin(new Point(200, 600));
for (var up = 1.5; up <= 150; up += 1.5)
{
    Thread.Sleep(2);
    window.TouchMove(slowly, new Point(200 + up * 0.4, 600 - up));
    Dispatcher.UIThread.RunJobs();
}
Check("A slow finger scrolls the day in the calendar", dayScroll.Extent.Height > dayScroll.Viewport.Height + 20
    && Math.Abs(dayScroll.Offset.Y - Math.Min(150, dayScroll.Extent.Height - dayScroll.Viewport.Height)) < 15 && calendarPage.Heading == "Today");
Thread.Sleep(220);
window.TouchEnd(slowly, new Point(260, 450));
dayScroll.Offset = default;
Settle();
calendarPage.GoBackCommand.Execute(null);
Check("Back a day shows yesterday", calendarPage.Heading != "Today");
calendarPage.GoTodayCommand.Execute(null);
calendarPage.ShowMonthCommand.Execute(null);
Settle();
calendarPage.OpenCommand.Execute(calendarPage.PickedEntries.First(e => e.Title == "Kendal Coffee, shop phase 2"));
Settle();
var eventPage = (EventViewModel)shell.Current!;
Check("An entry shows when, where with a map, who's coming, and Join for an online meeting",
    eventPage.HasLocation && eventPage.CanJoin && eventPage.HasPeople && eventPage.HasNotes);
Save("event");
eventPage.EditCommand.Execute(null);
Settle();
Check("An entry can be changed: what, where, the day and the times", shell.Current is EntryEditViewModel { AllDay: false, HasGuests: true });
Save("event-edit");
shell.Back();
shell.Take(new SharedToIgnis("Kendal Coffee's new opening hours", "Open until 18:00 on weekdays from January.\nhttps://kendalcoffee.co.za/hours", []));
Settle();
Check("Something shared from another app becomes a mail, a task or an entry", shell.Current is ShareViewModel { CanMail: true, CanKeep: true, HasDetail: true });
Save("share");
((ShareViewModel)shell.Current!).TaskCommand.Execute(null);
Settle();
Check("As a task it keeps the name, with the rest in its notes", shell.Current is TaskEditViewModel { Name: "Kendal Coffee's new opening hours" } sharedTask && sharedTask.Note.Contains("18:00", StringComparison.Ordinal));
shell.Back();
var homeToday = Webignite.Phone.PhoneWidgets.Today(shell.Services);
Check("The home screen's widgets have today and the unread mail on them", homeToday.Lines.Count > 1 && Webignite.Phone.PhoneWidgets.Mail(shell.Services).Heading.EndsWith("unread", StringComparison.Ordinal));
shell.ShowBillingCommand.Execute(null);
Settle();
var billingPage = (BillingViewModel)shell.Current!;
Check("Billing opens on invoices, newest first, with what's owed and overdue", billingPage.ShowsInvoices && billingPage.Documents.Count == 5
    && billingPage.Headline.Contains("overdue", StringComparison.Ordinal));
Check("With money on the screen it is kept out of Android's picture of recent apps", shell.ShowsMoney);
Save("billing");
Check("A problem coming up doesn't move the invoices either", StaysPut(billingPage));
billingPage.ShowQuotesCommand.Execute(null);
Settle();
Check("Quotes are a tap away", billingPage.Documents.Count == 2);
Save("billing-quotes");
shell.Services.Store.SetSetting("price-list", new List<Webignite.Core.Documents.PriceEntry>
{
    new() { Id = "care", Name = "Website care", Lines = [new Webignite.Core.Documents.Line { Description = "Website care, monthly", Quantity = 1, UnitPrice = 950m, Product = "Website care" }] },
    new() { Id = "shop", Name = "Online shop, up to 50 products", Lines = [new Webignite.Core.Documents.Line { Description = "Online shop", Quantity = 1, UnitPrice = 18500m }] },
});
billingPage.NewCommand.Execute(null);
var making = (DocumentEditViewModel)shell.Current!;
making.ClientName = "kend";
Settle();
Check("A new quote offers the clients that match what's typed", making.Suggestions.Count == 1);
making.PickClientCommand.Execute(making.Suggestions[0]);
making.AddPriceCommand.Execute(making.PriceChoices[1]);
making.AddLineCommand.Execute(null);
making.Lines[1].Description = "Photos for the shop, half a day";
making.Lines[1].Price = "2 400";
Settle();
Check("Its lines come from the price list or are typed, with the total as you go", making.Total == Webignite.Core.Documents.Money.Show(20900m));
Save("quote-new");
// Back with something typed asks first: above the lines, so it is in sight however far down the page was scrolled.
for (var blank = 0; blank < 4; blank++)
    making.AddLineCommand.Execute(null);
Settle();
window.GetVisualDescendants().OfType<DocumentEditView>().Single().GetVisualDescendants().OfType<ScrollViewer>().First().ScrollToEnd();
Settle();
shell.Back();
Settle();
var leaveQuestion = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LeaveQuestion");
Check("Back with something typed asks first, in sight however far down the page is",
    making.AskingToLeave && shell.Current == making && leaveQuestion.IsEffectivelyVisible && leaveQuestion.TranslatePoint(default, window)?.Y is >= 0 and < 300);
Save("quote-leave");
making.StayCommand.Execute(null);
Settle();
making.SaveCommand.Execute(null);
Settle();
Check("Saved, it's a draft to change, email or delete", shell.Current is DocumentViewModel { CanChange: true, CanEmail: true, HasPdf: true });
Save("quote-draft");
var (pdfName, pdf) = shell.Services.Billing.Pdf(((DocumentViewModel)shell.Current!).Stored!);
File.WriteAllBytes(Path.Combine(output, "phone-quote.pdf"), pdf);
Check("Its PDF is made on the phone", pdfName == "Quote Draft.pdf" && pdf.Length > 2000);
((DocumentViewModel)shell.Current!).DeleteCommand.Execute(null);
((DocumentViewModel)shell.Current!).ConfirmDeleteCommand.Execute(null);
shell.CloseNoteCommand.Execute(null);
Settle();
billingPage.ShowInvoicesCommand.Execute(null);
settings.LooksDark = true;
Save("billing-dark");
settings.LooksAsThePhone = true;
Settle();

phone.CanLock = true;
shell.LockNow();
Settle();
Check("Billing waits for the fingerprint, with the tabs still there", shell.IsLocked && shell.ShowsTabs);
Save("locked");
shell.ShowClientsCommand.Execute(null);
Settle();
Check("Nor is there money on the screen then for Android's picture of recent apps", !shell.ShowsMoney);
Check("Clients opens without it, and leaves out what's owed", !shell.IsLocked && ((ClientsViewModel)shell.Current!).Clients is { Count: 5 } unowed && unowed.All(c => !c.IsOwing));
Save("clients-locked");
clientsPage = (ClientsViewModel)shell.Current!;
clientsPage.OpenCommand.Execute(clientsPage.Clients.First(c => c.Name == "Kendal Coffee Roasters"));
Settle();
Settle();
Check("A client's quotes and invoices wait for it too", ((ClientViewModel)shell.Current!).HidesMoney);
Save("client-locked");

Console.WriteLine(failures == 0 ? "All phone checks passed." : $"{failures} phone check(s) failed.");
return failures == 0 ? 0 : 1;

void Check(string what, bool ok)
{
    Console.WriteLine((ok ? "OK   " : "FAIL ") + what);
    if (!ok)
        failures++;
}

void Settle()
{
    // A page reads its records away from the screen's thread, which takes as long as the PC is busy.
    var until = DateTime.UtcNow.AddSeconds(20);
    for (var i = 0; i < 5 || IsReading() && DateTime.UtcNow < until; i++)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(15);
    }
}

bool IsReading() => shell.Current switch
{
    BusinessPage page => !page.Reading.IsCompleted,
    ClientViewModel page => !page.Reading.IsCompleted,
    MailboxesViewModel page => !page.Reading.IsCompleted,
    TaskViewModel page => !page.Reading.IsCompleted,
    EventViewModel page => !page.Reading.IsCompleted,
    DocumentViewModel page => !page.Reading.IsCompleted,
    _ => false,
};

// Whether everything written in the upper half of the screen is still where it was once the page says something is wrong.
bool StaysPut(PhonePage page)
{
    var before = Written();
    page.Message = "Couldn't reach the sync server. Check that the phone is online.";
    page.MessageIsProblem = true;
    Settle();
    var after = Written();
    page.Message = "";
    page.MessageIsProblem = false;
    Settle();
    return before.Count > 3 && before.SequenceEqual(after);

    List<(string, double)> Written() => [.. window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is (TextBlock or Webignite.Phone.Controls.SwipeRow))
        .Select(c => (c is TextBlock words ? words.Text ?? "" : c.GetType().Name, c.TranslatePoint(default, window)?.Y ?? -1))
        .Where(c => c.Item2 is >= 0 and < 430)];
}

void Wait(Task task)
{
    while (!task.IsCompleted)
        Settle();
    task.GetAwaiter().GetResult();
    Settle();
}

void Save(string name)
{
    Settle();
    using var frame = window.CaptureRenderedFrame();
    using var file = File.Create(Path.Combine(output, "phone-" + name + ".png"));
    frame?.Save(file, new PngBitmapEncoderOptions());
    Console.WriteLine("Saved phone-" + name);
    Narrow(name);
}

// The same screen on a narrow phone, 360 wide: no button may be cut off by the side of the screen or its card.
void Narrow(string name)
{
    window.Width = 360;
    Settle();
    var cut = window.GetVisualDescendants().OfType<Button>()
        .Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0 && !b.GetVisualAncestors().OfType<ScrollViewer>().Any(s => s.Classes.Contains("chips")))
        .Where(b => b.TranslatePoint(new Point(b.Bounds.Width, 0), window) is { } right && (right.X > 360.5 || right.X - b.Bounds.Width < -20.5)
            || b.GetVisualAncestors().OfType<Border>().FirstOrDefault(a => a.Classes.Contains("card") || a.Classes.Contains("problem")) is { } card
                && b.TranslatePoint(new Point(b.Bounds.Width, 0), card) is { } edge && edge.X > card.Bounds.Width + 0.5)
        .Select(b => b.Content as string ?? ToolTip.GetTip(b) as string ?? b.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text ?? "a button").ToList();
    if (cut.Count > 0)
        Check($"On a narrow phone {name} cuts off: {string.Join(", ", cut)}", false);
    window.Width = 412;
    Settle();
}

// Five clients, their people, the quotes and invoices the PC would send over, and my tasks.
void SeedBusiness()
{
    var store = shell.Services.Store;
    var today = DateOnly.FromDateTime(DateTime.Now);
    Webignite.Core.Projects.MyWorkLine Task(string id, string title, string? where, int dueIn, int? hour = null) => new()
    {
        Id = id, Title = title, Where = where, Due = today.AddDays(dueIn), DueTime = hour is { } h ? new TimeOnly(h, 0) : null,
    };
    var personal = RandomNumberGenerator.GetBytes(Webignite.Core.Phone.PersonalLock.KeyBytes);
    phone.Secrets.Write("webignite-personal-key", Convert.ToBase64String(personal));
    Webignite.Core.Calendar.CalendarEvent Entry(string id, string title, int dayIn, int? hour, int minutes = 60) => new()
    {
        Id = id, Title = title, Date = today.AddDays(dayIn), Start = hour is { } h ? new TimeOnly(h, 0) : null,
        End = hour is { } e ? new TimeOnly(e, 0).AddMinutes(minutes) : null,
    };
    store.SetSetting(Webignite.Services.SyncService.MyCalendarName, new Dictionary<string, Webignite.Core.Calendar.MyCalendarCopy>
    {
        ["me"] = Webignite.Core.Calendar.MyCalendarCopies.Make("me",
        [
            Entry("standup", "Team check-in", 0, 8, 30) with { JoinLink = "https://meet.google.com/abc-defg-hij", Attendees = ["Hannah"] },
            Entry("kendal", "Kendal Coffee, shop phase 2", 0, 11, 90) with
            {
                Location = "14 Bree Street, Cape Town", JoinLink = "https://teams.microsoft.com/l/meetup-join/kendal",
                Attendees = ["Thandi Mokoena", "Sipho Dlamini"], Notes = "Go through the wholesale pages and the delivery prices. Bring the sitemap.",
            },
            Entry("dentist", "Dentist", 0, 16, 45) with { Location = "Claremont Dental, Main Road" },
            Entry("quote", "Call Bramley Builders about the quote", 0, 12, 30),
            Entry("handover", "Website handover, Karoo Homes", -12, 10),
            Entry("leave", "Hannah on leave", 1, null),
            Entry("greenway", "Greenway SEO review", 1, 10) with { JoinLink = "https://zoom.us/j/123456789", Attendees = ["Leah Green"] },
            Entry("fairfield", "Photos at Fairfield Physio", 3, 9, 120) with { Location = "Fairfield Physio, Rondebosch" },
            Entry("karoo", "Karoo Guest Farm, new site kick-off", 8, 14) with { JoinLink = "https://meet.google.com/xyz-abcd-efg" },
            Entry("yearend", "Year-end function", 10, 18, 180) with { Location = "The Old Biscuit Mill, Woodstock" },
        ], today, personal),
    });
    store.SetSetting(Webignite.Services.SyncService.MyWorkName, new Dictionary<string, Webignite.Core.Projects.MyWorkCopy>
    {
        ["me"] = new("me",
        [
            Task("sitemap", "Send Thandi the new sitemap", "Kendal Coffee website", -2) with
            {
                WaitingFor = "Thandi", WaitingSince = today.AddDays(-3), ClientId = "kendal",
                Notes = "The version with the shop and wholesale pages. She wants to check it with Sipho before we build.",
            },
            Task("menu", "Check the mobile menu on the staging site", "Kendal Coffee website", 0, 10) with { Priority = Webignite.Core.Projects.TaskPriority.High },
            Task("bank", "Phone the bank about the card", null, 0, 14) with { Todo = true, Where = null },
            Task("photos", "Pick photos for the Fairfield home page", "Fairfield Physio", 0),
            Task("seo", "Monthly SEO report for Greenway", "Greenway SEO", 2),
            Task("quote", "Draft the Bramley Builders quote", "From Hannah", 3),
            Task("hosting", "Renew Karoo Guest Farm hosting", "Karoo Guest Farm", 12),
            new() { Id = "ideas", Title = "Ideas for the Ignis showcase", Todo = true },
        ]),
    });
    store.SaveClient(new Webignite.Core.Clients.Client
    {
        Id = "kendal", Name = "Kendal Coffee Roasters", ContactPerson = "Thandi Mokoena", Phone = "021 555 0101",
        Email = "accounts@kendalcoffee.co.za", Website = "kendalcoffee.co.za", Address = "14 Bree Street, Cape Town, 8001",
        Notes = "Prefers WhatsApp for quick questions. Invoices to accounts@.",
    });
    store.SaveClient(new Webignite.Core.Clients.Client { Id = "fairfield", Name = "Fairfield Physio", ContactPerson = "Lucy Fairfield", Email = "lucy@fairfieldphysio.co.za" });
    store.SaveClient(new Webignite.Core.Clients.Client { Id = "greenway", Name = "Greenway Landscaping", ContactPerson = "Leah Green", Email = "leah@greenway.co.za" });
    store.SaveClient(new Webignite.Core.Clients.Client { Id = "bramley", Name = "Bramley Builders", ContactPerson = "Pieter van Wyk", Phone = "011 555 0180" });
    store.SaveClient(new Webignite.Core.Clients.Client { Id = "karoo", Name = "Karoo Guest Farm", Email = "stay@karoofarm.co.za" });
    store.SaveContact(new Webignite.Core.Clients.Person
    {
        Id = "thandi", Name = "Thandi Mokoena", Role = "Owner", ClientId = "kendal", Changed = DateTimeOffset.UtcNow,
        Phones = [new("Mobile", "082 555 0199")], Emails = [new("Work", "thandi@kendalcoffee.co.za")],
    });
    store.SaveContact(new Webignite.Core.Clients.Person
    {
        Id = "sipho", Name = "Sipho Dlamini", Role = "Accounts", ClientId = "kendal", Changed = DateTimeOffset.UtcNow,
        Emails = [new("Accounts", "accounts@kendalcoffee.co.za")],
    });
    void Doc(Webignite.Core.Documents.DocumentKind kind, string number, string customer, int daysAgo, int dueIn, decimal? owing, bool paid,
        params (string What, decimal Qty, decimal Price)[] lines)
    {
        var total = lines.Sum(l => l.Qty * l.Price);
        store.Save(new Webignite.Core.Documents.StoredDocument
        {
            Id = Webignite.Core.Documents.StoredDocument.NewId(),
            Status = Webignite.Core.Documents.DocumentStatus.InXero,
            Xero = new Webignite.Core.Documents.XeroLink
            {
                Id = Guid.NewGuid().ToString(), Number = number, AmountDue = owing, Checked = DateTimeOffset.UtcNow,
                Status = kind == Webignite.Core.Documents.DocumentKind.Quote ? Webignite.Core.Documents.XeroStatuses.Sent : Webignite.Core.Documents.XeroStatuses.Authorised,
                PaidOn = paid ? today.AddDays(-daysAgo + 5) : null,
            },
            Settled = paid ? new Webignite.Core.Documents.SettledState { On = DateTimeOffset.UtcNow, As = Webignite.Core.Documents.Settlement.Paid } : null,
            Document = new Webignite.Core.Documents.Document
            {
                Kind = kind,
                Origin = Webignite.Core.Documents.DocumentOrigin.New,
                Customer = new Webignite.Core.Documents.Customer { Name = customer },
                Date = today.AddDays(-daysAgo),
                DueOrExpiryDate = today.AddDays(-daysAgo + dueIn),
                Lines = [.. lines.Select(l => new Webignite.Core.Documents.Line { Description = l.What, Quantity = l.Qty, UnitPrice = l.Price })],
                Subtotal = total,
                Total = total,
            },
        });
    }
    var invoice = Webignite.Core.Documents.DocumentKind.Invoice;
    var quote = Webignite.Core.Documents.DocumentKind.Quote;
    Doc(invoice, "INV-0112", "Kendal Coffee Roasters", 24, 14, 2725m, false, ("Website care, November", 1, 950m), ("Product photos added to the shop", 3, 350m), ("Hosting, December", 1, 725m));
    Doc(invoice, "INV-0107", "Kendal Coffee Roasters", 45, 14, 0m, true, ("Website care, October", 1, 950m));
    Doc(quote, "QU-0031", "Kendal Coffee Roasters", 3, 30, null, false, ("Online shop, phase 2", 1, 18500m));
    Doc(invoice, "INV-0113", "Fairfield Physio", 6, 14, 3400m, false, ("Bookings page", 1, 3400m));
    Doc(invoice, "INV-0110", "Greenway Landscaping", 30, 14, 0m, true, ("Contact form fix", 2, 450m));
    Doc(invoice, "INV-0111", "Bramley Builders", 28, 30, 0m, true, ("Project gallery", 1, 4200m));
    Doc(quote, "QU-0030", "Karoo Guest Farm", 12, 30, null, false, ("New website, five pages", 1, 14500m), ("Booking calendar", 1, 2500m));
}

static MailAccount Mailbox(string address, string name) => new()
{
    Id = Guid.NewGuid().ToString("N"),
    DisplayName = name,
    Address = address,
    ImapHost = "127.0.0.1",
    ImapPort = 1,
    SmtpHost = "127.0.0.1",
    SmtpPort = 1,
};

MailAccount Seed()
{
    var store = shell.Services.Store;
    var work = store.SaveMailAccount(Mailbox("eddie@webignite.co.za", "Eddie, Webignite"));
    var accounts = store.SaveMailAccount(Mailbox("accounts@webignite.co.za", "Webignite Accounts"));
    phone.Secrets.Write(Webignite.Mail.MailService.SecretName(work), "pw");
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox, Unread = 2 });
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "INBOX/Clients", Name = "Clients" });
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "INBOX/Supplier invoices", Name = "Supplier invoices" });
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "Sent", Name = "Sent", Role = FolderRole.Sent });
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "Drafts", Name = "Drafts", Role = FolderRole.Drafts });
    store.SaveMailFolder(new MailFolder { AccountId = accounts.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox, Unread = 1 });
    store.SaveMailFolder(new MailFolder { AccountId = accounts.Id, Path = "Sent", Name = "Sent", Role = FolderRole.Sent });
    var now = DateTimeOffset.Now;
    MailSummary Mail(uint uid, TimeSpan ago, string name, string address, string subject, string preview, bool seen, bool attached = false) => new()
    {
        AccountId = work.Id, Folder = "INBOX", Uid = uid, Date = now - ago, From = new MailPerson(name, address),
        To = [new MailPerson("Eddie", "eddie@webignite.co.za")], Subject = subject, Preview = preview, Seen = seen, HasAttachments = attached,
    };
    store.SaveMailSummaries([
        Mail(46, TimeSpan.FromMinutes(12), "Lucy Fairfield", "lucy@fairfieldphysio.co.za", "Bookings page", "Morning Eddie, could we add the Saturday slots to the bookings page before the holidays?", false),
        Mail(45, TimeSpan.FromHours(2), "Leah Green", "leah@greenway.co.za", "Contact form broken", "Hi Eddie, the form on the contact page sends nothing since yesterday. Screenshot attached.", false, attached: true),
        Mail(44, TimeSpan.FromHours(6), "Kendal Coffee Roasters", "accounts@kendalcoffee.co.za", "Re: Invoice INV-0107", "Thanks, paid this morning. Proof of payment attached.", true, attached: true),
        Mail(43, TimeSpan.FromDays(1.2), "xneelo", "noreply@xneelo.co.za", "Your domain renews in 30 days", "webignite.co.za renews on 9 January 2027.", true),
        Mail(42, TimeSpan.FromDays(3), "Bramley Builders", "pieter@bramleybuilders.co.za", "Photos for the new site", "Hi Eddie, here are the photos from the Sandton job.", true, attached: true),
        Mail(41, TimeSpan.FromDays(40), "Fairfield Physio", "admin@fairfieldphysio.co.za", "Monthly SEO report", "Thanks for the report, all looks good.", true),
    ]);
    store.SaveMailSummaries([
        Mail(7, TimeSpan.FromHours(4), "Standard Bank", "statements@standardbank.co.za", "Your November statement", "Your statement for the business account is ready.", false) with
        {
            AccountId = accounts.Id, To = [new MailPerson("Webignite Accounts", "accounts@webignite.co.za")],
        },
    ]);
    var mime = "From: Leah Green <leah@greenway.co.za>\r\nTo: Eddie <eddie@webignite.co.za>\r\nSubject: Contact form broken\r\n" +
        "Date: " + (now - TimeSpan.FromHours(2)).ToString("r", System.Globalization.CultureInfo.InvariantCulture) + "\r\nMessage-ID: <form@greenway.co.za>\r\n" +
        "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"b\"\r\n\r\n--b\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n" +
        "Hi Eddie,\r\n\r\nThe form on the contact page sends nothing since yesterday. I've tried it on my phone and the PC.\r\n\r\n" +
        "Screenshot attached.\r\n\r\nThanks,\r\nLeah\r\n--b\r\nContent-Type: image/png; name=\"form.png\"\r\nContent-Disposition: attachment; filename=\"form.png\"\r\n" +
        "Content-Transfer-Encoding: base64\r\n\r\n" + Convert.ToBase64String(new byte[2400]) + "\r\n--b--\r\n";
    store.SaveMailBody(work.Id, "INBOX", 45, Encoding.UTF8.GetBytes(mime));
    return work;
}

/// <summary>A phone for the pictures: a throwaway folder and passwords kept in memory.</summary>
internal sealed class StandInPhone : IPhone, IDisposable
{
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    public string DataFolder { get; } = Path.Combine(Path.GetTempPath(), "ignis-phone-shots-" + Guid.NewGuid().ToString("N"));
    public ISecretStore Secrets { get; } = new MemorySecretStore();
    public bool CanLock { get; set; }
    public bool CanNotify { get; set; } = true;
    public void OpenNotificationSettings() { }
    public int Version => 42;
    public string VersionName => "0.1.42";
    public string DeviceName => "Ignis on a phone for the pictures";
    public string? NextScan { get; set; }
    public byte[] VaultKey() => key;
    public Task<bool> UnlockAsync() => new TaskCompletionSource<bool>().Task;
    public Task<string?> ScanQrAsync() => Task.FromResult(NextScan);
    public IMailViewer NewMailViewer() => throw new NotSupportedException();
    public bool OpenLink(Uri link) => true;
    public Task<IReadOnlyList<PickedFile>> PickFilesAsync() => Task.FromResult<IReadOnlyList<PickedFile>>([]);
    public Task<bool> SaveFileAsync(string name, byte[] data) => Task.FromResult(false);
    public void LookAgainAt(DateTimeOffset when) { }

    public void RemindAt(DateTimeOffset? when) { }

    public void DrawWidgets() { }
    public Task<PickedFile?> TakePhotoAsync() => Task.FromResult<PickedFile?>(null);
    public Task OpenFileAsync(string name, string contentType, byte[] data) => Task.CompletedTask;
    public void Dispose()
    {
        try
        {
            Directory.Delete(DataFolder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
