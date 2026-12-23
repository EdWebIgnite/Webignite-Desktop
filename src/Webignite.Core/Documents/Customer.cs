namespace Webignite.Core.Documents;

public sealed record Customer
{
    public required string Name { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Attention { get; init; }
    public IReadOnlyList<string> AddressLines { get; init; } = [];
    public string? City { get; init; }
    public string? Region { get; init; }
    public string? PostalCode { get; init; }
    public string? Country { get; init; }

    /// <summary>
    /// The customer under the name typed in the editor. The email, address and phone an import, Xero or an assistant
    /// gave go only with the customer they were given for: another name starts clean, so an invoice never carries one
    /// client's address to another. The same name typed differently, or <paramref name="client"/> having the same
    /// email (a spelling put right), keeps them.
    /// </summary>
    public Customer Named(string name, Clients.Client? client)
    {
        var same = Clients.ClientDirectory.Key(name) == Clients.ClientDirectory.Key(Name)
            || Email is { Length: > 0 } email && client?.Email is { } theirs && theirs.Contains(email.Trim(), StringComparison.OrdinalIgnoreCase);
        return same ? this with { Name = name.Trim() } : new Customer { Name = name.Trim() };
    }

    /// <summary>Their VAT number, as saved on the client when the document was made; printed on a tax invoice.</summary>
    public string? VatNumber { get; init; }

    /// <summary>Their client is marked zero-rated (outside South Africa), so a VAT registered document charges 0%.</summary>
    public bool ZeroRated { get; init; }
}
