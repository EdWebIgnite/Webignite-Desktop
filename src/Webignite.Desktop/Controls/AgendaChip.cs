using Avalonia.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A calendar item's box, coloured by kind (or by the person's own colours, <see cref="ChipPainter"/>) and struck through when done (styles in Views/AgendaChips.axaml).
/// Its DataContext is an <see cref="AgendaItemViewModel"/>; each page puts its own text inside.
/// </summary>
public sealed class AgendaChip : Border
{
    protected override Type StyleKeyOverride => typeof(Border);

    public AgendaChip() => Classes.Add("chip");

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        var item = DataContext as AgendaItemViewModel;
        Classes.Set("task", item?.IsTask == true);
        Classes.Set("quote", item?.IsQuote == true);
        Classes.Set("invoice", item?.IsInvoice == true);
        Classes.Set("done", item?.IsDone == true);
        // A colour of the person's own (by diary, person or kind) is set on the chip itself, over the kind's look;
        // the brushes are shared, so no chip holds one of its own.
        if (item?.Look is { } look)
        {
            if (look.Back is { } back)
                Background = back;
            else
                ClearValue(BackgroundProperty);
            BorderBrush = look.Stripe;
        }
        else
        {
            ClearValue(BackgroundProperty);
            ClearValue(BorderBrushProperty);
        }
    }
}
