using Webignite.Core.Finance;

namespace Webignite.Desktop.ViewModels;

public partial class MoneyViewModel
{
    /// <summary>The shops as they were at the last refresh, so each row shows its shop's name over the bank's text.</summary>
    internal ShopSettings ShopList { get; private set; } = new();

    /// <summary>Set by the page: asks for a new shop's name next to the row, starting from the given text; null when cancelled.</summary>
    public Func<string, Task<string?>>? AskShopName { get; set; }
}
