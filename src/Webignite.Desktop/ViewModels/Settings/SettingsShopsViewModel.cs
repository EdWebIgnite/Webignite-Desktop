using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Finance;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Shops: the shops named with their spellings (<see cref="Shops"/>), each spelling a chip (typed and Enter to
/// add, × to take off), how many spends of the last year each matches, and Remove; then look-alike bank texts not
/// covered yet, with Group these as…. Every change is saved at once (setting <c>shops</c>, shared with the other PC)
/// with Undo, through <see cref="ShopEditing"/>. The spends keep the bank's own text whatever is changed here.
/// </summary>
public sealed partial class SettingsShopsViewModel : ObservableObject
{
    public const int LookBackDays = 365;
    private readonly AppServices services;

    /// <summary>Made empty, so it costs nothing until the section opens and calls <see cref="Refresh"/>.</summary>
    public SettingsShopsViewModel(AppServices services) => this.services = services;

    public ObservableCollection<ShopEditRow> Shops { get; } = [];
    public ObservableCollection<ShopIdeaRow> Ideas { get; } = [];

    public bool HasShops => Shops.Count > 0;
    public bool HasIdeas => Ideas.Count > 0;

    [ObservableProperty] public partial string NewName { get; set; } = "";
    [ObservableProperty] public partial string NewSpelling { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";

    /// <summary>Reads the shops and the last year's spends again.</summary>
    public void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var spends = services.Store.ListEntries(today.AddDays(-LookBackDays), today).Where(e => e.Kind == EntryKind.Expense).ToList();
        var shops = services.Settings.Shops;
        Shops.Clear();
        foreach (var shop in shops.Shops.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
            Shops.Add(new ShopEditRow(shop, Core.Finance.Shops.Count(shop, shops, spends), this));
        Ideas.Clear();
        foreach (var idea in Core.Finance.Shops.Alike(spends.Select(e => e.Party), shops))
            Ideas.Add(new ShopIdeaRow(idea, this));
        OnPropertyChanged(nameof(HasShops));
        OnPropertyChanged(nameof(HasIdeas));
    }

    private void Save(ShopSettings changed, string what) => ShopEditing.Save(services, changed, what, Refresh);

    /// <summary>Add shop: a name and, if typed, its first spelling.</summary>
    [RelayCommand]
    private void AddShop()
    {
        var name = NewName.Trim();
        if (name.Length == 0)
        {
            Message = "Type the shop's name as you'd like to see it, e.g. Pret A Manger.";
            return;
        }
        var shops = services.Settings.Shops;
        var spellings = NewSpelling.Trim() is { Length: > 0 } spelling ? new[] { spelling } : [];
        Save(Core.Finance.Shops.Add(shops, name, spellings), Core.Finance.Shops.Named(shops, name) is null ? $"Added the shop {name}" : $"Added to {name}");
        NewName = NewSpelling = Message = "";
    }

    internal void AddSpelling(Shop shop, string spelling)
    {
        spelling = spelling.Trim();
        if (spelling.Length == 0)
            return;
        var before = services.Settings.Shops;
        var changed = Core.Finance.Shops.Add(before, shop.Name, [spelling]);
        if (Core.Finance.Shops.Named(changed, shop.Name)?.Spellings.Count == Core.Finance.Shops.Named(before, shop.Name)?.Spellings.Count)
        {
            Message = $"{spelling} is already one of {shop.Name}'s spellings, or too short to match anything.";
            return;
        }
        Message = "";
        Save(changed, $"Added {spelling} to {shop.Name}");
    }

    internal void RemoveSpelling(Shop shop, string spelling) =>
        Save(Core.Finance.Shops.RemoveSpelling(services.Settings.Shops, shop.Name, spelling), $"Took {spelling} off {shop.Name}");

    internal void Remove(Shop shop) =>
        Save(Core.Finance.Shops.Remove(services.Settings.Shops, shop.Name), $"Removed the shop {shop.Name}. Its spends show the bank's text again");

    internal void Group(ShopIdea idea, string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            Message = "Give the shop a name first.";
            return;
        }
        Message = "";
        Save(Core.Finance.Shops.Add(services.Settings.Shops, name, idea.Spellings.Select(Core.Finance.Shops.SpellingFrom)),
            $"Grouped {Wording.Count(idea.Spellings.Count, "spelling")} as {name}");
    }
}

/// <summary>One shop in Settings: its name, its spellings as chips, how many spends it matches, and Remove.</summary>
public sealed partial class ShopEditRow(Shop shop, int spends, SettingsShopsViewModel owner) : ObservableObject
{
    public string Name => shop.Name;
    public IReadOnlyList<ShopChip> Spellings { get; } = [.. shop.Spellings.Select(s => new ShopChip(shop, s, owner))];
    public string Matches => spends switch
    {
        0 => "No spends in the last year",
        _ => Wording.Count(spends, "spend") + " in the last year",
    };

    /// <summary>The spelling being typed; Enter adds it.</summary>
    [ObservableProperty] public partial string NewSpelling { get; set; } = "";

    [RelayCommand]
    private void AddSpelling()
    {
        owner.AddSpelling(shop, NewSpelling);
        NewSpelling = "";
    }

    [RelayCommand]
    private void Remove() => owner.Remove(shop);
}

/// <summary>A spelling shown as a chip, with × to take it off.</summary>
public sealed partial class ShopChip(Shop shop, string spelling, SettingsShopsViewModel owner)
{
    public string Text => spelling;
    public string Tip => Core.Finance.Shops.IsDomain(spelling) ? "A web address: receipts mailed from it count as this shop" : "Take this spelling off";

    [RelayCommand]
    private void Remove() => owner.RemoveSpelling(shop, spelling);
}

/// <summary>Bank texts that look like one shop, with a name to group them under.</summary>
public sealed partial class ShopIdeaRow(ShopIdea idea, SettingsShopsViewModel owner) : ObservableObject
{
    public string Spellings => string.Join(", ", idea.Spellings);

    [ObservableProperty] public partial string Name { get; set; } = idea.Name;

    [RelayCommand]
    private void Group() => owner.Group(idea, Name);
}
