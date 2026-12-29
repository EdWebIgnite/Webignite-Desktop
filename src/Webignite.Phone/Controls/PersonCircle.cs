using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Webignite.Core.Clients;

namespace Webignite.Phone.Controls;

/// <summary>The round badge with a client's initials, the same letters and colour as on the PC (<see cref="Monogram"/>).</summary>
public sealed class PersonCircle : Control
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<PersonCircle, string?>(nameof(Text));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<PersonCircle, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<PersonCircle, IBrush?>(nameof(Ink));

    private IDisposable? fill;

    static PersonCircle() => AffectsRender<PersonCircle>(TextProperty, FillProperty, InkProperty);

    public PersonCircle()
    {
        (Width, Height) = (42, 42);
        Bind(InkProperty, this.GetResourceObservable("OnPerson"));
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != TextProperty)
            return;
        fill?.Dispose();
        var colour = Monogram.Colour(Text);
        fill = Bind(FillProperty, this.GetResourceObservable("Person" + char.ToUpperInvariant(colour[0]) + colour[1..]));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Bounds.Size;
        context.DrawEllipse(Fill, null, new Rect(size));
        var letters = new FormattedText(Monogram.Initials(Text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty), weight: FontWeight.SemiBold), size.Height * 0.36, Ink);
        context.DrawText(letters, new Point((size.Width - letters.Width) / 2, (size.Height - letters.Height) / 2));
    }
}
