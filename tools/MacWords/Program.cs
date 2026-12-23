using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Webignite.Core.Mac;

// Puts the Mac's words into the source before the Mac app is built, on GitHub, in a copy that is thrown away: the
// screens (.axaml) and the text in quotes in the code. What the words are is in MacWords, in Core.
if (args is not [var folder, ..] || !Directory.Exists(folder))
{
    Console.Error.WriteLine("Give the folder with the source to reword, a copy: its files are changed.");
    return 1;
}
var changed = 0;
var show = args.Contains("--show");
foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
{
    var parts = Path.GetRelativePath(folder, path).Split(Path.DirectorySeparatorChar);
    // The words themselves, the notes on past versions, and what goes to someone else (an invite, the server, the
    // phone) stay as written.
    if (parts.Any(p => p is "bin" or "obj" or "Webignite.Server" or "Webignite.Phone" or "Webignite.Phone.Android") || parts[^1] is "MacWords.cs" or "InvitePackage.cs" or "WhatsNew.cs")
        continue;
    var before = Path.GetExtension(path) is ".axaml" or ".cs" ? File.ReadAllText(path) : null;
    if (before is null)
        continue;
    var after = path.EndsWith(".axaml", StringComparison.Ordinal) ? MacWords.Say(before) : Code(before);
    if (after == before)
        continue;
    File.WriteAllText(path, after, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    changed++;
    if (show)
        foreach (var (was, now) in before.Split('\n').Zip(after.Split('\n')).Where(l => l.First != l.Second))
            Console.WriteLine($"{parts[^1]}: {now.Trim()}");
}
Console.WriteLine($"{changed} files reworded for the Mac.");
return 0;

static string Code(string source)
{
    var changes = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantTokens()
        .Where(t => t.Kind() is SyntaxKind.StringLiteralToken or SyntaxKind.InterpolatedStringTextToken
            or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken)
        // A shortcut on its own is one the app keeps and compares, not words; it is named as it is shown (Here.KeyNames).
        .Where(t => !Kept().IsMatch(t.Text))
        .Select(t => (t.Span, Now: MacWords.Say(t.Text), Was: t.Text))
        .Where(t => t.Now != t.Was)
        .Select(t => new TextChange(t.Span, t.Now));
    return SourceText.From(source).WithChanges(changes).ToString();
}

partial class Program
{
    [GeneratedRegex("^\"Ctrl\\+Alt\\+[A-Z]\"$")]
    private static partial Regex Kept();
}
