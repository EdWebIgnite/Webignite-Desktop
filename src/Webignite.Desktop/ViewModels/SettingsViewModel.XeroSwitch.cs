using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Xero;

namespace Webignite.Desktop.ViewModels;

// Settings, Xero, Use Xero: the one switch for everything to do with Xero. Switching it off asks first, as anything
// still open in Xero is then run here; switching it on just shows Connect Xero again.
public partial class SettingsViewModel
{
    /// <summary>Whether Xero is used. Unticking it asks first (<see cref="XeroOffQuestion"/>); nothing changes until the yes.</summary>
    public bool UseXero
    {
        get => services.UsesXero;
        set
        {
            if (value == services.UsesXero)
                return;
            if (!value)
            {
                XeroOffQuestion = XeroSwitch.OffQuestion(XeroSwitch.ToTakeOver(services.Documents.List()));
                AskingXeroOff = true;
                // The box stays ticked until the yes.
                Avalonia.Threading.Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(UseXero)));
                return;
            }
            services.Settings.Documents = services.Settings.Documents with { UseXero = true };
            XeroSwitchMessage = "Xero is on again. Connect it below if it isn't connected yet.";
            XeroSwitched();
        }
    }

    /// <summary>Whether Xero is used, for showing or hiding Xero's parts of Settings.</summary>
    public bool UsesXero => services.UsesXero;

    [ObservableProperty]
    public partial bool AskingXeroOff { get; set; }

    [ObservableProperty]
    public partial string XeroOffQuestion { get; set; } = "";

    [ObservableProperty]
    public partial string XeroSwitchMessage { get; set; } = "";

    public string XeroOffYes => XeroSwitch.OffYes;

    /// <summary>Stops using Xero: anything still open in it is taken over here, then Xero's parts hide everywhere.</summary>
    [RelayCommand]
    private void StopXero()
    {
        AskingXeroOff = false;
        services.Settings.Documents = services.Settings.Documents with { UseXero = false };
        var taken = services.TakeOverFromXero();
        XeroSwitchMessage = taken switch
        {
            0 => "Xero is off. Quotes and invoices are numbered, emailed and paid in Ignis.",
            1 => "Xero is off. The quote or invoice that was open in Xero is run in Ignis now.",
            _ => $"Xero is off. The {taken} quotes and invoices that were open in Xero are run in Ignis now.",
        };
        XeroSwitched();
    }

    [RelayCommand]
    private void KeepXero() => AskingXeroOff = false;

    // What changes with the switch on this page.
    private void XeroSwitched()
    {
        foreach (var name in new[] { nameof(UseXero), nameof(UsesXero), nameof(EmailsIntro), nameof(StandardWordingLabel), nameof(GuideTip), nameof(NumbersTitle), nameof(NumbersNote) })
            OnPropertyChanged(name);
        UpdateXeroStatus();
    }

    /// <summary>What the email wording card says it is for.</summary>
    public string EmailsIntro => UsesXero
        ? "Paste your Xero email templates here (in Xero: Settings, Email settings, Templates). They're sent from the mailbox ticked for invoices, with Xero's PDF attached."
        : "The wording of the mails that go with quotes, invoices, reminders and statements. They're sent from the mailbox ticked for invoices, with the PDF attached.";

    public string StandardWordingLabel => UsesXero ? "Use Xero's standard wording" : "Use the standard wording";

    public string GuideTip => UsesXero ? "Xero, ChatGPT and a look round the main pages" : "ChatGPT and a look round the main pages";

    public string NumbersTitle => UsesXero ? "Where quotes and invoices are made" : "Quote and invoice numbers";

    public string NumbersNote =>
        $"They carry on from the highest number you have{(UsesXero ? ", Xero's included" : "")}. Type another to jump ahead or start a new run. "
        + (services.Numbers.Shared
            ? "The sync server gives each number when a draft is made final, so every PC counts in one list."
            : "A number typed on a draft is used for that one if no other document has it.")
        + (services.Numbers.ServerTooOld ? " " + Webignite.Services.NumberGiver.UpdateTheServer : "");
}
