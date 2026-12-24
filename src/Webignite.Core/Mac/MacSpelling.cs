using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Webignite.Core.Writing;

namespace Webignite.Core.Mac;

/// <summary>
/// The Mac's own spell checker, the one its other apps use, so words added in one are known in the others. Made the
/// first time something is written, never at start-up. Answers are kept, so each word is asked once. Used on the
/// screen's thread.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacSpelling : ISpelling, IDisposable
{
    private const int MaxRemembered = 5000;
    private const string Library = "/usr/lib/libobjc.A.dylib";
    private readonly Dictionary<string, bool> known = new(StringComparer.Ordinal);
    private readonly string name;
    // The words ignored are kept with a number the Mac gives out, and forgotten when it is handed back.
    private readonly nint ignoredWith;
    private bool closed;

    private MacSpelling(string name)
    {
        this.name = name;
        ignoredWith = ObjC.Send(ObjC.Class("NSSpellChecker"), "uniqueSpellDocumentTag");
    }

    public string Language => Tag(name);

    public int Revision { get; private set; }

    /// <summary>The languages this Mac can check, as tags: en-GB, af-ZA.</summary>
    public static IReadOnlyList<string> Languages() => [.. Names().Select(Tag)];

    /// <summary>A checker for the languages wanted that the Mac has, checked together (or the closest it has). Null when it has none.</summary>
    public static ISpelling? Open(IReadOnlyList<string> wanted)
    {
        var names = Names();
        var checkers = Spelling.PickAll(wanted, [.. names.Select(Tag)])
            .Select(tag => (ISpelling)new MacSpelling(names.First(n => Tag(n) == tag))).ToList();
        return checkers.Count switch { 0 => null, 1 => checkers[0], _ => new MultiSpelling(checkers) };
    }

    public bool IsWrong(string word)
    {
        if (closed || word.Length == 0)
            return false;
        if (known.TryGetValue(word, out var wrong))
            return wrong;
        var found = Check(Checker, ObjC.Selector("checkSpellingOfString:startingAt:language:wrap:inSpellDocumentWithTag:wordCount:"),
            ObjC.Text(word), 0, ObjC.Text(name), false, ignoredWith, IntPtr.Zero);
        wrong = found.Length > 0;
        if (known.Count >= MaxRemembered)
            known.Clear();
        known[word] = wrong;
        return wrong;
    }

    public IReadOnlyList<string> Suggest(string word) => closed ? [] :
        [.. List(Guess(Checker, ObjC.Selector("guessesForWordRange:inString:language:inSpellDocumentWithTag:"),
            new Range(0, word.Length), ObjC.Text(word), ObjC.Text(name), ignoredWith)).Take(6)];

    public void Add(string word)
    {
        ObjC.Send(Checker, "learnWord:", ObjC.Text(word));
        Forget(word);
    }

    /// <summary>Takes back a word that was added. Only for trying the checker out.</summary>
    public void Unlearn(string word)
    {
        ObjC.Send(Checker, "unlearnWord:", ObjC.Text(word));
        Forget(word);
    }

    public void Ignore(string word)
    {
        ObjC.Send(Checker, "ignoreWord:inSpellDocumentWithTag:", ObjC.Text(word), ignoredWith);
        Forget(word);
    }

    public void Dispose()
    {
        if (closed)
            return;
        closed = true;
        ObjC.Send(Checker, "closeSpellDocumentWithTag:", ignoredWith);
        known.Clear();
    }

    private void Forget(string word)
    {
        known.Remove(word);
        Revision++;
    }

    private static IntPtr Checker => ObjC.Send(ObjC.Class("NSSpellChecker"), "sharedSpellChecker");

    // As the Mac names them: en_GB, and "Library" ones a person put in themselves by the name of their file.
    private static List<string> Names() => List(ObjC.Send(Checker, "availableLanguages"));

    private static string Tag(string name) => name.Replace('_', '-');

    private static List<string> List(IntPtr array)
    {
        var count = array == IntPtr.Zero ? 0 : (int)ObjC.Send(array, "count");
        return [.. Enumerable.Range(0, count).Select(i => ObjC.Words(ObjC.Send(array, "objectAtIndex:", i))).OfType<string>()];
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Range(nint Start, nint Length);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern Range Check(IntPtr to, IntPtr selector, IntPtr text, nint start, IntPtr language,
        [MarshalAs(UnmanagedType.I1)] bool wrap, nint ignored, IntPtr words);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Guess(IntPtr to, IntPtr selector, Range word, IntPtr text, IntPtr language, nint ignored);
}
