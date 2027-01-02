using System.Globalization;
using Webignite.Core.Files;

namespace Webignite.Core.Projects;

/// <summary>How often an answer was given, and how many of those who answered that is, from 0 to 1.</summary>
public sealed record FormAnswer(string Text, int Times, double Share);

/// <summary>
/// One question of a form's results: a count per answer for a question with set answers, else every answer as written.
/// <see cref="Average"/> is there for a scale of numbers, such as 1 to 5; <see cref="Several"/> when people could pick more than one.
/// </summary>
public sealed record FormQuestion(string Title, int Answered, IReadOnlyList<FormAnswer> Answers, IReadOnlyList<string> Texts, double? Average = null, bool Several = false)
{
    public bool HasSetAnswers => Answers.Count > 0;
}

/// <summary>The results of a form, as its tool exports them: a row of questions, then a row for each person who answered.</summary>
public sealed record FormSummary(int Responses, IReadOnlyList<FormQuestion> Questions);

/// <summary>
/// Reads the results file of a form or survey (a CSV, or an Excel workbook from Google Forms or Microsoft Forms) into a
/// summary. Which questions have set answers isn't in the file, so it is worked out from the answers: a few that come back
/// again and again are set answers, and the rest is what people wrote.
/// </summary>
public static class FormResults
{
    /// <summary>More different answers than this isn't a question with set answers.</summary>
    private const int MostAnswers = 15;

    /// <summary>An answer longer than this was written, not picked.</summary>
    private const int LongestPicked = 90;

    // What the tools put beside the answers: when, and who. Not questions.
    private static readonly HashSet<string> Beside = new(StringComparer.OrdinalIgnoreCase)
    {
        "timestamp", "id", "#", "start time", "completion time", "last modified time", "start date", "end date", "submit date", "submitted at", "submission date",
        "submission id", "response id", "respondent id", "collector id", "date created", "date modified", "ip address", "language", "network id", "email", "email address",
        "username", "stage date (utc)", "start date (utc)", "submit date (utc)", "response type", "tags", "token", "score", "total points", "quiz feedback",
    };

    private static readonly HashSet<string> YesNo = new(StringComparer.OrdinalIgnoreCase) { "yes", "no", "maybe", "true", "false", "not sure", "n/a" };

    public static bool CanRead(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() is ".csv" or ".xlsx";

    /// <summary>The summary of a results file; null when it has no answers that can be read.</summary>
    public static FormSummary? Read(string fileName, byte[] bytes)
    {
        try
        {
            return Summarise(Path.GetExtension(fileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                ? SheetText.Rows(new MemoryStream(bytes))
                : Csv.Read(TextFiles.Decode(bytes)));
        }
        catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    public static FormSummary? Summarise(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (rows.Count == 0)
            return null;
        var heads = rows[0];
        var people = rows.Skip(1).Where(r => r.Any(c => c.Trim().Length > 0)).ToList();
        // Microsoft Forms puts who answered beside when they did; on its own, Name is a question.
        var named = heads.Any(h => h.Trim().Equals("Completion time", StringComparison.OrdinalIgnoreCase));
        var questions = new List<FormQuestion>();
        for (var column = 0; column < heads.Count; column++)
        {
            var title = heads[column].Trim();
            if (title.Length == 0 || Beside.Contains(title) || (named && title.Equals("Name", StringComparison.OrdinalIgnoreCase)) || IsMark(title))
                continue;
            questions.Add(Question(title, [.. people.Select(p => column < p.Count ? p[column].Trim() : "").Where(a => a.Length > 0)]));
        }
        return questions.Count == 0 ? null : new FormSummary(people.Count, questions);
    }

    // Microsoft Forms puts a quiz's points and feedback in columns of their own beside each question.
    private static bool IsMark(string title) => title.StartsWith("Points - ", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Feedback - ", StringComparison.OrdinalIgnoreCase);

    private static FormQuestion Question(string title, List<string> answers)
    {
        if (answers.Count == 0)
            return new(title, 0, [], []);
        // Microsoft Forms ends each pick of several with a semicolon; Google Forms puts a comma between them.
        if (answers.All(a => a.EndsWith(';')) && Picked(answers, ';') is { } microsoft)
            return new(title, answers.Count, microsoft, [], Several: true);
        var whole = answers.Distinct(StringComparer.OrdinalIgnoreCase).Count();
        // Commas are between picks only when the picks come back in other mixes: "Yes, mostly" is one answer.
        var parts = answers.SelectMany(a => Split(a, ',')).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (parts < whole && Picked(answers, ',') is { } google)
            return new(title, answers.Count, google, [], Several: true);
        return Counted(answers, answers.Count) is { } counted
            ? new(title, answers.Count, counted, [], Scale(answers))
            : new(title, answers.Count, [], answers);
    }

    private static string[] Split(string answer, char by) => answer.Split(by, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static List<FormAnswer>? Picked(List<string> answers, char by) =>
        Counted([.. answers.SelectMany(a => Split(a, by).Distinct(StringComparer.OrdinalIgnoreCase))], answers.Count);

    // The answers counted, when they look like set ones: few, short, and given more than once. Null for what people wrote.
    private static List<FormAnswer>? Counted(List<string> picks, int answered)
    {
        var groups = picks.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        var numbers = picks.All(p => OnScale(p) is not null);
        var known = numbers || picks.All(YesNo.Contains);
        if (groups.Count > MostAnswers || picks.Any(p => p.Length > LongestPicked || p.Contains('\n', StringComparison.Ordinal)) || (!known && groups.Count * 1.5 > picks.Count))
            return null;
        var ordered = numbers ? groups.OrderBy(g => OnScale(g.Key)) : groups.OrderByDescending(g => g.Count());
        return [.. ordered.Select(g => new FormAnswer(g.Key, g.Count(), (double)g.Count() / answered))];
    }

    // A whole number from 0 to 10, as ratings are.
    private static int? OnScale(string answer) =>
        double.TryParse(answer, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 10 && n == Math.Floor(n) ? (int)n : null;

    private static double? Scale(List<string> answers) => answers.All(a => OnScale(a) is not null) ? answers.Average(a => (double)OnScale(a)!) : null;
}
