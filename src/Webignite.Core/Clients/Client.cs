namespace Webignite.Core.Clients;

/// <summary>A client of Webignite: who they are and how to reach them.</summary>
public sealed record Client
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>The business they are known by, e.g. "G3", when <see cref="Name"/> is the person Xero bills. Their folder is named after it.</summary>
    public string? Company { get; init; }

    /// <summary>We work with them ourselves, not through another studio: their folder goes with the other direct clients'.</summary>
    public bool Direct { get; init; }

    /// <summary>What they are called day to day: the company when there is one, else the name.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Called => string.IsNullOrWhiteSpace(Company) ? Name : Company.Trim();

    public string? ContactPerson { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Website { get; init; }
    public string? Address { get; init; }
    public string? Notes { get; init; }

    /// <summary>The person from Contacts who is this client's contact person; their name and number show here.</summary>
    public string? MainContactId { get; init; }

    /// <summary>The person from Contacts who gets invoices (and whatever has no person of its own); their address is first in Email.</summary>
    public string? BillingContactId { get; init; }

    /// <summary>Who gets quotes, when that isn't whoever gets invoices.</summary>
    public string? QuoteContactId { get; init; }

    /// <summary>Who gets statements and reminders, when that isn't whoever gets invoices.</summary>
    public string? StatementContactId { get; init; }

    /// <summary>Who gets mail about the work (proofs, the checklist), when that isn't the contact person.</summary>
    public string? ProjectContactId { get; init; }

    /// <summary>Everyone else who gets quotes, after <see cref="QuoteContactId"/> (<see cref="ClientMailTo"/>).</summary>
    public IReadOnlyList<string> QuoteAlso { get; init; } = [];

    /// <summary>Everyone else who gets invoices, after <see cref="BillingContactId"/>.</summary>
    public IReadOnlyList<string> InvoiceAlso { get; init; } = [];

    /// <summary>Everyone else who gets statements and reminders, after <see cref="StatementContactId"/>.</summary>
    public IReadOnlyList<string> StatementAlso { get; init; } = [];

    /// <summary>Everyone else who gets mail about the work, after <see cref="ProjectContactId"/>.</summary>
    public IReadOnlyList<string> ProjectAlso { get; init; } = [];

    /// <summary>What the client was called before, so credit held for them is still found (<see cref="ClientNames"/>).</summary>
    public IReadOnlyList<string> FormerNames { get; init; } = [];

    /// <summary>The matching contact in Xero, once known.</summary>
    public string? XeroContactId { get; init; }

    /// <summary>What an hour of work for this client is charged at, in Rand. Projects can set their own.</summary>
    public decimal? HourlyRate { get; init; }

    /// <summary>Their VAT number, if they are VAT registered; printed on our tax invoices to them.</summary>
    public string? VatNumber { get; init; }

    /// <summary>
    /// They are outside South Africa, so once Webignite is VAT registered their invoices are zero-rated (0%) as
    /// exported services, instead of carrying VAT at the standard rate.
    /// </summary>
    public bool ZeroRated { get; init; }

    /// <summary>Dated notes: calls, meetings, decisions. Newest first.</summary>
    public IReadOnlyList<ClientNote> Log { get; init; } = [];

    /// <summary>The client's folder, when picked by hand; otherwise found by name in the main client folder.</summary>
    public string? Folder { get; init; }

    /// <summary>Files about this client (contracts, briefs), linked where they already live, e.g. OneDrive.</summary>
    public IReadOnlyList<ClientFile> Files { get; init; } = [];

    /// <summary>What's still needed from them for a new site. Empty until onboarding is started.</summary>
    public IReadOnlyList<OnboardingItem> Onboarding { get; init; } = [];

    /// <summary>When onboarding was started, for "waiting since".</summary>
    public DateOnly? OnboardingStarted { get; init; }

    /// <summary>Pieces of work for this client, e.g. "New website" or "Monthly SEO", for logging time against.</summary>
    public IReadOnlyList<ClientProject> Projects { get; init; } = [];

    public DateTimeOffset Created { get; init; }

    /// <summary>When it was last saved on any PC, so the later copy wins when the two of you sync.</summary>
    public DateTimeOffset Updated { get; init; }

    /// <summary>
    /// Claude or ChatGPT changed the client's email or name: shown on the client's page and stopping the email and Xero
    /// steps until Eddie says it's right, as a mail could have tricked them into it.
    /// </summary>
    public ClientCheck? Check { get; init; }

    /// <summary>Changes to the details Claude or ChatGPT suggested, waiting for Eddie to accept them (<see cref="ClientSuggestions"/>).</summary>
    public ClientSuggestion? Suggested { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>What an assistant changed on a client that Eddie should check, and when.</summary>
public sealed record ClientCheck(string What, DateTimeOffset At, string Who);

/// <summary>A piece of work for a client. Finished projects are kept for their time but no longer offered.</summary>
public sealed record ClientProject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public bool Finished { get; init; }

    /// <summary>The hourly rate for this project when it differs from the client's, in Rand.</summary>
    public decimal? HourlyRate { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}
