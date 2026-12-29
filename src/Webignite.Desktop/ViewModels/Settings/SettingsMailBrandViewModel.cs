using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

// Settings, Email wording: how quote and invoice mails look (the branded layout around the words). Shared with the
// other PC, like the wording; kept in settings rather than in the app, as it holds the bank account.
public sealed partial class SettingsMailBrandViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices services;

    public SettingsMailBrandViewModel(AppServices services)
    {
        this.services = services;
        Boxes = new("your mail layout", () => string.Join('\n', BrandCompany, BrandAddress, BrandPhone, BrandEmail, BrandWebsite, BrandBank, BrandTerms, BrandPayFast, brandLogoData?.Base64));
        BrandFors = Choices();
        BrandFor = BrandFors[0];
    }

    internal TypedBoxes Boxes { get; }

    // What was typed for a company (none for the shared branding) before another one was picked, and not saved yet.
    private readonly Dictionary<string, MailBrand> typedFor = new(StringComparer.Ordinal);

    /// <summary>Whether branding is typed and not saved, for the company shown or for one picked before it.</summary>
    internal bool HasTyped => Boxes.IsTyped || typedFor.Count > 0;

    /// <summary>Reads the companies and the saved branding again, unless something typed here isn't saved yet.</summary>
    public void Refresh()
    {
        var now = Choices();
        if (!now.SequenceEqual(BrandFors))
        {
            var picked = BrandCompanyId;
            // The company shown was taken off: what is typed for it has nowhere to go.
            var gone = now.All(c => c.Value != picked);
            readingCompanies = true;
            BrandFors = now;
            BrandFor = now.FirstOrDefault(c => c.Value == picked) ?? now[0];
            readingCompanies = false;
            if (gone)
                LoadBrand();
            foreach (var id in typedFor.Keys.Where(id => id.Length > 0 && now.All(c => c.Value != id)).ToList())
                typedFor.Remove(id);
        }
        Boxes.Read(LoadBrand);
        OnPropertyChanged(nameof(HasOwnBrand));
    }

    private bool readingCompanies;

    private List<Choice<string?>> Choices() =>
        [new Choice<string?>("Every company (shared)", null), .. services.Settings.Companies.Companies.Select(c => new Choice<string?>(c.Name, c.Id))];

    /// <summary>Whose branding is shown: the shared one, or a company's own, which its quotes and invoices use instead.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompanies))]
    public partial IReadOnlyList<Choice<string?>> BrandFors { get; private set; }

    public bool HasCompanies => BrandFors.Count > 1;

    [ObservableProperty]
    public partial Choice<string?> BrandFor { get; set; }

    // What is typed for the one shown is kept for when it is picked again, as it isn't saved yet.
    partial void OnBrandForChanging(Choice<string?> oldValue, Choice<string?> newValue)
    {
        if (!readingCompanies && Boxes.IsTyped)
            typedFor[oldValue?.Value ?? ""] = Typed();
    }

    partial void OnBrandForChanged(Choice<string?> value)
    {
        OnPropertyChanged(nameof(HasOwnBrand));
        if (readingCompanies)
            return;
        LoadBrand();
        BrandProblem = false;
        if (typedFor.Remove(value?.Value ?? "", out var typed))
        {
            Show(typed);
            BrandMessage = "This is as you typed it before, and isn't saved yet.";
        }
        else
            BrandMessage = value?.Value is { } id && !services.Settings.CompanyBrands.ContainsKey(id)
                ? $"{value.Label} uses the shared branding until you save its own here." : "";
        if (typedFor.Count > 0)
            BrandMessage = (BrandMessage + $" What you typed for {string.Join(" and ", BrandFors.Where(c => typedFor.ContainsKey(c.Value ?? "")).Select(c => c.Value is null ? "every company" : c.Label))} is kept there, not saved yet.").Trim();
    }

    private string? BrandCompanyId => BrandFor?.Value;

    /// <summary>The company shown has branding of its own, so it can go back to the shared one.</summary>
    public bool HasOwnBrand => BrandCompanyId is { } id && services.Settings.CompanyBrands.ContainsKey(id);

    /// <summary>Takes a company's own branding off, so its mails use the shared one again. Undo brings it back.</summary>
    [RelayCommand]
    private void UseSharedBrand()
    {
        if (BrandCompanyId is not { } id || !services.Settings.CompanyBrands.TryGetValue(id, out var own))
            return;
        var name = BrandFor.Label;
        services.Settings.RemoveBrandOf(id);
        LoadBrand();
        OnPropertyChanged(nameof(HasOwnBrand));
        SayBrand($"{name} uses the shared branding again.", problem: false);
        services.OfferUndo($"Took off {name}'s own branding", () =>
        {
            services.Settings.SetBrandFor(id, own);
            Refresh();
            SayBrand("", problem: false);
        });
    }

    /// <summary>Settings was let go: the picture drawn here is freed.</summary>
    public void Dispose()
    {
        var logo = BrandLogo;
        BrandLogo = null;
        logo?.Dispose();
    }

    [ObservableProperty] public partial string BrandCompany { get; set; } = "";
    [ObservableProperty] public partial string BrandAddress { get; set; } = "";
    [ObservableProperty] public partial string BrandPhone { get; set; } = "";
    [ObservableProperty] public partial string BrandEmail { get; set; } = "";
    [ObservableProperty] public partial string BrandWebsite { get; set; } = "";
    [ObservableProperty] public partial string BrandBank { get; set; } = "";
    [ObservableProperty] public partial string BrandTerms { get; set; } = "";
    [ObservableProperty] public partial string BrandPayFast { get; set; } = "";
    [ObservableProperty] public partial string BrandMessage { get; set; } = "";
    [ObservableProperty] public partial bool BrandProblem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBrandLogo))]
    public partial Bitmap? BrandLogo { get; private set; }

    public bool HasBrandLogo => BrandLogo is not null;

    private (string Base64, string Type)? brandLogoData;

    public void LoadBrand()
    {
        Show(services.Settings.BrandFor(BrandCompanyId));
        Boxes.Kept();
    }

    private void Show(MailBrand brand)
    {
        BrandCompany = brand.CompanyName;
        BrandAddress = brand.Address;
        BrandPhone = brand.Phone;
        BrandEmail = brand.Email;
        BrandWebsite = brand.Website;
        BrandBank = brand.BankDetails;
        BrandTerms = brand.TermsLink;
        BrandPayFast = brand.PayFastMerchantId;
        ShowLogo(brand.Logo is { Length: > 0 } logo ? (logo, brand.LogoType) : null);
    }

    /// <summary>The logo picked in the view: PNG or JPEG, at most 400 KB.</summary>
    public void SetBrandLogo(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > MailBrand.LargestLogo)
        {
            SayBrand("The logo must be a PNG or JPEG under 400 KB. Make it smaller (Smaller pictures, under Tools, can do it) and try again.", problem: true);
            return;
        }
        var type = Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" ? "image/jpeg" : "image/png";
        ShowLogo((Convert.ToBase64String(File.ReadAllBytes(path)), type));
        SayBrand("Logo picked. Save to keep it.", problem: false);
    }

    [RelayCommand]
    private void RemoveBrandLogo()
    {
        ShowLogo(null);
        SayBrand("Logo taken off. Save to keep it that way.", problem: false);
    }

    [RelayCommand]
    private void SaveBrand()
    {
        if (!TermsFine())
            return;
        services.Settings.SetBrandFor(BrandCompanyId, Typed());
        Boxes.Kept();
        OnPropertyChanged(nameof(HasOwnBrand));
        SayBrand(BrandCompanyId is null
            ? $"Saved at {DateTime.Now:HH:mm}. Quote and invoice mails now go out in this layout, on both PCs."
            : $"Saved at {DateTime.Now:HH:mm}. {BrandFor.Label}'s quotes and invoices now go out in this layout, on both PCs.", problem: false);
    }

    private bool TermsFine()
    {
        if (BrandTerms.Trim() is not { Length: > 0 } terms || MailBrand.IsWebAddress(terms))
            return true;
        SayBrand("The terms link should be a full web address, starting with https://.", problem: true);
        return false;
    }

    // The branding as it stands in the boxes, saved or not.
    private MailBrand Typed() => new()
    {
        Logo = brandLogoData?.Base64,
        LogoType = brandLogoData?.Type ?? "image/png",
        CompanyName = BrandCompany.Trim(),
        Address = BrandAddress.Trim(),
        Phone = BrandPhone.Trim(),
        Email = BrandEmail.Trim(),
        Website = BrandWebsite.Trim(),
        BankDetails = BrandBank.Trim(),
        TermsLink = BrandTerms.Trim(),
        PayFastMerchantId = BrandPayFast.Trim(),
    };

    /// <summary>
    /// Opens a sample invoice mail to yourself in the layout as it stands in the boxes, to see how it looks before
    /// clients do. Nothing is saved by it: the branding is used on both PCs, so that is for Save.
    /// </summary>
    [RelayCommand]
    private void SendBrandTest()
    {
        if (!TermsFine())
            return;
        var brand = Typed();
        if (services.Drafts.InvoiceMailboxFor(BrandCompanyId) is not { } mailbox)
        {
            SayBrand(MailDrafts.NoInvoiceMailbox, problem: true);
            return;
        }
        var sample = new DocumentEmailValues
        {
            Kind = DocumentKind.Invoice,
            ContactName = "Test client",
            Number = "INV-TEST",
            Total = 1000m,
            AmountDue = 1000m,
            DueOrExpiryDate = DateOnly.FromDateTime(DateTime.Today).AddDays(7),
            OnlineLink = services.UsesXero ? "https://www.xero.com" : null,
            TradingName = services.SenderName(BrandCompanyId),
        };
        var opened = services.Drafts.Open(new MailDraft(mailbox, mailbox.Address, "Test: how our invoice mails look",
            services.UsesXero ? "Hi,\n\nThis is how an invoice mail looks. The button would open the invoice in Xero.\n\nThanks" : "Hi,\n\nThis is how an invoice mail looks.\n\nThanks")
        {
            Note = "A test to yourself. It goes out in the branded layout, so you see what clients see.",
            Layout = () => DocumentMailLayout.Build(sample, brand, mailbox.Address),
        });
        SayBrand(!opened ? MailDrafts.AnotherOpen : "The test mail is open in Mail. Send it to see it in your inbox."
            + (Boxes.IsTyped ? " What you changed here isn't saved yet." : ""), problem: !opened);
    }

    private void ShowLogo((string Base64, string Type)? logo)
    {
        brandLogoData = logo;
        var old = BrandLogo;
        BrandLogo = null;
        old?.Dispose();
        if (logo is { } data)
        {
            try
            {
                using var stream = new MemoryStream(Convert.FromBase64String(data.Base64));
                BrandLogo = Bitmap.DecodeToHeight(stream, 60);
            }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                brandLogoData = null;
                SayBrand("That picture couldn't be read. Pick a PNG or JPEG.", problem: true);
            }
        }
    }

    private void SayBrand(string message, bool problem)
    {
        BrandMessage = message;
        BrandProblem = problem;
    }
}
