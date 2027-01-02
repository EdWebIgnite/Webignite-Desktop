namespace Webignite.Core.Layout;

/// <summary>
/// A part of Ignis a business can switch off when it doesn't use it (Settings, Features). Off, it is hidden everywhere
/// (menus, search, the pages that show it, the assistants' tools) and its data is kept, so switching it back on brings
/// everything back.
/// </summary>
public enum Feature
{
    Time,
    ProjectPeople,
    ProjectGlance,
    ClientNeeds,
    Forms,
    Feedback,
    ProjectLinks,
    TimelinePhases,
    Sessions,
}

/// <summary>One feature as Settings lists it: the key it is stored under, its name, a line on what it is, and the assistants' tools that belong to it.</summary>
public sealed record FeatureInfo(Feature Feature, string Key, string Title, string Line, IReadOnlyList<string> AssistantTools);

/// <summary>Every feature that can be switched off, in the order Settings lists them.</summary>
public static class FeatureCatalogue
{
    /// <summary>The shared setting the switches are kept under: the same for everyone in the workspace.</summary>
    public const string SettingName = "features";

    public static readonly IReadOnlyList<FeatureInfo> All =
    [
        new(Feature.ProjectGlance, "project-glance", "All projects at a glance", "Every running project in one table: status, next milestone, progress, due date and who's on it.", []),
        new(Feature.ProjectPeople, "project-people", "People on projects", "The client's people on each project, with their role and who gets updates.", []),
        new(Feature.ProjectLinks, "project-links", "Waiting on other projects", "A task can wait on a task in another project, not only in its own.", []),
        new(Feature.TimelinePhases, "timeline-phases", "Phases on the Timeline", "A project's headings as phases that fold up, milestones as diamonds, and a zoom from weeks to quarters for long projects.", []),
        new(Feature.ClientNeeds, "client-needs", "Needed from the client", "What each project is waiting on from its client, and a mail with the list.", []),
        new(Feature.Forms, "forms", "Forms and surveys", "Forms run for a project in another tool, such as Google Forms: who they're for, when they close, and a summary of the results.", []),
        new(Feature.Feedback, "feedback", "Feedback from the client", "Offers a mail that asks the client how it went when a milestone or phase is done, and keeps their replies and ratings with the project.", []),
        new(Feature.Sessions, "project-meetings", "Meetings on projects", "A project's meetings with their notes: lines marked as actions become tasks in one step, and the notes go out as a mail.", []),
        new(Feature.Time, "time", "Time", "Log hours with a timer or by hand, see them per client and project, and invoice them.", ["list_time", "log_time"]),
    ];

    public static FeatureInfo Of(Feature feature) => All.First(f => f.Feature == feature);

    /// <summary>Whether an assistant is offered this tool: only while the feature it belongs to, if any, is on.</summary>
    public static bool OffersTool(FeatureSettings settings, string tool) =>
        All.All(f => settings.Has(f.Feature) || !f.AssistantTools.Contains(tool, StringComparer.Ordinal));
}

/// <summary>
/// Which features are switched off, for the whole workspace (setting <c>features</c>, shared, so a switch on one PC
/// reaches the other and the later change wins). Only what is off is kept, by key, so a feature added later starts on.
/// A key this version doesn't know (from a newer one) is kept as it is.
/// </summary>
public sealed record FeatureSettings
{
    public IReadOnlyList<string> Off { get; init; } = [];

    public bool Has(Feature feature) => !Off.Contains(FeatureCatalogue.Of(feature).Key, StringComparer.Ordinal);

    public FeatureSettings With(Feature feature, bool on)
    {
        var key = FeatureCatalogue.Of(feature).Key;
        var off = Off.Where(k => k != key);
        return this with { Off = on ? [.. off] : [.. off, key] };
    }

    /// <summary>The same switches, whatever order they were switched in.</summary>
    public bool Equals(FeatureSettings? other) =>
        other is not null && Off.Order(StringComparer.Ordinal).SequenceEqual(other.Off.Order(StringComparer.Ordinal), StringComparer.Ordinal);

    public override int GetHashCode() => Off.Count;
}

/// <summary>
/// The personal assistant tools' switch: for running someone else's admin, on this PC only (setting <c>pa-tools</c>,
/// not shared), off to start. Claude and ChatGPT are offered the tools for card spends, the Friday reconcile and the
/// month-end only while it is on, as the connector shares this PC's store.
/// </summary>
public static class PaSwitch
{
    public const string SettingName = "pa-tools";

    public static IReadOnlyList<string> AssistantTools { get; } = ["card_spends", "friday_reconcile", "month_end"];

    /// <summary>Whether an assistant is offered this tool: a personal assistant tool only while the switch is on.</summary>
    public static bool OffersTool(bool on, string tool) => on || !AssistantTools.Contains(tool, StringComparer.Ordinal);
}
