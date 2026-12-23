using System.Text.RegularExpressions;

namespace Webignite.Core.Calendar;

/// <summary>One line of a calendar file: its name, its parameters, its value, and the line as it was written.</summary>
internal sealed record InviteLine(string Name, string Parameters, string Value, string Raw);

/// <summary>
/// A calendar file (.ics) taken apart into lines: how it was sent (METHOD), the time zones it describes, and the first
/// event's own lines. What a part inside the event says (a VALARM reminder) is left out.
/// </summary>
internal sealed record InviteText(string Method, IReadOnlyList<string> Zones, IReadOnlyList<InviteLine> Lines)
{
    public InviteLine? First(string name) => Lines.FirstOrDefault(l => l.Name == name);

    /// <summary>Null when there is no event in it.</summary>
    public static InviteText? Read(string? calendar)
    {
        if (string.IsNullOrWhiteSpace(calendar))
            return null;
        // A long line is carried over onto the next, which then starts with a space or tab.
        var unfolded = Regex.Replace(calendar.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), @"\n[ \t]", "");
        var method = "";
        var zones = new List<string>();
        var lines = new List<InviteLine>();
        var (inEvent, inZone, read, inside) = (false, false, false, 0);
        foreach (var line in unfolded.Split('\n'))
        {
            var bare = line.Trim();
            bool Is(string what) => bare.Equals(what, StringComparison.OrdinalIgnoreCase);
            if (inEvent)
            {
                // Only the first event is read; a zone may still be described after it.
                if (Is("END:VEVENT"))
                    (inEvent, read) = (false, true);
                else if (bare.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
                    inside++;
                else if (bare.StartsWith("END:", StringComparison.OrdinalIgnoreCase))
                    inside = Math.Max(0, inside - 1);
                else if (inside == 0 && Line(line) is { } said)
                    lines.Add(said);
            }
            else if (!read && Is("BEGIN:VEVENT"))
                inEvent = true;
            else if (inZone || Is("BEGIN:VTIMEZONE"))
            {
                if (bare.Length > 0)
                    zones.Add(bare);
                inZone = !Is("END:VTIMEZONE");
            }
            else if (!read && Line(line) is { Name: "METHOD" } how)
                method = how.Value.Trim().ToUpperInvariant();
        }
        return lines.Count > 0 ? new InviteText(method, zones, lines) : null;
    }

    private static InviteLine? Line(string line)
    {
        var colon = NameEnds(line);
        if (colon <= 0)
            return null;
        var name = line[..colon];
        var semi = name.IndexOf(';', StringComparison.Ordinal);
        return new InviteLine((semi < 0 ? name : name[..semi]).Trim().ToUpperInvariant(), semi < 0 ? "" : name[(semi + 1)..], line[(colon + 1)..], line.TrimEnd());
    }

    // Where a line's name and parameters end: the first colon outside quotes, as Outlook quotes a zone like
    // TZID="(UTC+02:00) Harare, Pretoria". -1 when there is none.
    private static int NameEnds(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
                quoted = !quoted;
            else if (line[i] == ':' && !quoted)
                return i;
        }
        return -1;
    }

    /// <summary>One parameter of a line ("CN" of <c>CN="Naidoo; Thandi";ROLE=CHAIR</c>), without its quotes; null when it isn't there.</summary>
    public static string? Parameter(string parameters, string name)
    {
        var quoted = false;
        var from = 0;
        for (var i = 0; i <= parameters.Length; i++)
        {
            if (i < parameters.Length && parameters[i] == '"')
                quoted = !quoted;
            if (i < parameters.Length && (parameters[i] != ';' || quoted))
                continue;
            var part = parameters[from..i];
            if (part.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
                return part[(name.Length + 1)..].Trim().Trim('"');
            from = i + 1;
        }
        return null;
    }

    public static string Unescape(string value) => value.Replace("\\n", "\n", StringComparison.OrdinalIgnoreCase)
        .Replace("\\,", ",", StringComparison.Ordinal).Replace(@"\;", ";", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal).Trim();
}
