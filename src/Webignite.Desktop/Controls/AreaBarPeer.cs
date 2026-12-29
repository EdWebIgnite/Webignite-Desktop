using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Controls;

/// <summary>What a screen reader is told of an <see cref="AreaBar"/>: a row of tabs. The bar draws its tabs itself, so they are named here.</summary>
public sealed class AreaBarPeer(AreaBar bar) : ControlAutomationPeer(bar)
{
    private IReadOnlyList<BarTab>? made;
    private List<AutomationPeer> tabs = [];

    internal AreaBar Bar { get; } = bar;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tab;

    protected override IReadOnlyList<AutomationPeer> GetOrCreateChildrenCore()
    {
        if (!ReferenceEquals(made, Bar.Tabs))
        {
            made = Bar.Tabs;
            tabs = [.. (made ?? []).Select(t => new AreaBarTabPeer(this, t))];
        }
        return tabs;
    }
}

/// <summary>One tab of an <see cref="AreaBar"/>, read out by its name and opened as a click would.</summary>
public sealed class AreaBarTabPeer(AreaBarPeer row, BarTab tab) : AutomationPeer, IInvokeProvider
{
    public void Invoke() => tab.PickCommand.Execute(null);

    protected override void BringIntoViewCore() => row.BringIntoView();
    protected override string? GetAcceleratorKeyCore() => null;
    protected override string? GetAccessKeyCore() => null;
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
    protected override string? GetAutomationIdCore() => null;

    protected override Rect GetBoundingRectangleCore() =>
        TopLevel.GetTopLevel(row.Bar) is { } root && row.Bar.TransformToVisual(root) is { } to ? row.Bar.PlaceOf(tab).TransformToAABB(to) : default;

    protected override IReadOnlyList<AutomationPeer> GetOrCreateChildrenCore() => [];
    protected override string GetClassNameCore() => nameof(BarTab);
    protected override AutomationPeer? GetLabeledByCore() => null;
    protected override string? GetNameCore() => tab.Title;
    protected override string? GetItemStatusCore() => tab.IsOn ? "Selected" : null;
    protected override AutomationPeer? GetParentCore() => row;
    protected override bool HasKeyboardFocusCore() => false;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    protected override bool IsEnabledCore() => true;
    protected override bool IsKeyboardFocusableCore() => false;
    protected override void SetFocusCore() => row.SetFocus();
    protected override bool ShowContextMenuCore() => false;
    protected override bool TrySetParent(AutomationPeer? parent) => false;
}
