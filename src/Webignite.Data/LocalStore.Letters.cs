using Webignite.Core.Letters;

namespace Webignite.Data;

/// <summary>Letters, and their words in a row of their own so the list stays quick.</summary>
public sealed partial class LocalStore
{
    private const string LetterContext = "letter:";
    private const string LetterBodyContext = "letterbody:";

    public IReadOnlyList<Letter> ListLetters() => ReadAll<Letter>(LetterContext, "SELECT id, payload FROM letters");

    public Letter? FindLetter(string id) => Find<Letter>("letters", LetterContext, id);

    /// <summary>The letter and its words (as HTML), together.</summary>
    public Letter SaveLetter(Letter letter, string html) => InOneGo(() =>
    {
        Put("letter_bodies", LetterBodyContext, letter.Id, new NoteBodyText(html));
        return Put("letters", LetterContext, letter.Id, letter);
    });

    /// <summary>A letter's words as HTML, or "" when it has none.</summary>
    public string LetterBody(string id) => Find<NoteBodyText>("letter_bodies", LetterBodyContext, id)?.Html ?? "";

    public void DeleteLetter(string id) => InOneGo(() =>
    {
        Remove("letters", id);
        Remove("letter_bodies", id);
        return 0;
    });
}
