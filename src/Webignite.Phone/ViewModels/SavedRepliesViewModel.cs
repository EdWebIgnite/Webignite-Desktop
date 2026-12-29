using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>Words written often, kept on the phone: tapping one puts it in the mail, with {name} and {client} filled in as on the PC.</summary>
public sealed partial class SavedRepliesViewModel : PhonePage
{
    private const string SettingName = "phone-saved-replies";
    private readonly Action<string> insert;

    public SavedRepliesViewModel(PhoneShell shell, string typed, Action<string> insert) : base(shell)
    {
        this.insert = insert;
        Text = typed.Trim();
        Replies = Services.Store.GetSetting<List<SavedReply>>(SettingName) ?? [];
    }

    public override string Title => "Saved replies";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<SavedReply> Replies { get; private set; }

    public bool IsEmpty => Replies.Count == 0;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Text { get; set; }

    [RelayCommand]
    private void Use(SavedReply reply)
    {
        Shell.Back();
        insert(reply.Text);
    }

    [RelayCommand]
    private void Add()
    {
        var problems = SavedReplies.Check(Name, Text, Replies);
        if (problems.Count > 0)
        {
            Say(string.Join(" ", problems), problem: true);
            return;
        }
        Say("");
        Keep([.. Replies, new SavedReply(SavedReply.NewId(), Name.Trim(), Text.Trim())]);
        (Name, Text) = ("", "");
    }

    [RelayCommand]
    private void Remove(SavedReply reply)
    {
        var before = Replies;
        Keep([.. Replies.Where(r => r.Id != reply.Id)]);
        Shell.Tell(reply.Name + " is gone.", actionText: "Undo", action: () =>
        {
            Keep(before);
            return Task.CompletedTask;
        });
    }

    private void Keep(IReadOnlyList<SavedReply> replies)
    {
        Services.Store.SetSetting(SettingName, replies.ToList());
        Replies = replies;
    }
}
