namespace Webignite.Core.Projects;

/// <summary>
/// Words typed in a box on a project or task and not yet sent or added (a comment, a new task's name, a message, a
/// status update), kept by what they are for, so going to another task or project and back, or closing the app, loses
/// nothing. Emptying the box, or sending it, lets them go. On this PC only.
/// </summary>
public sealed record HalfTyped
{
    /// <summary>The most kept: boxes left half-typed and never gone back to don't pile up.</summary>
    public const int Most = 100;

    /// <summary>The words by box, the one typed in last at the end.</summary>
    public IReadOnlyList<HalfTypedBox> Boxes { get; init; } = [];

    public string this[string box] => Boxes.FirstOrDefault(b => b.Box == box)?.Text ?? "";

    /// <summary>With a box's words as they are now; the same record when nothing changed.</summary>
    public HalfTyped With(string box, string text)
    {
        if (this[box] == text)
            return this;
        var others = Boxes.Where(b => b.Box != box);
        return new HalfTyped { Boxes = [.. (string.IsNullOrWhiteSpace(text) ? others : others.Append(new HalfTypedBox(box, text))).TakeLast(Most)] };
    }
}

/// <summary>A box, such as "comment:{task}", and what is typed in it.</summary>
public sealed record HalfTypedBox(string Box, string Text);
