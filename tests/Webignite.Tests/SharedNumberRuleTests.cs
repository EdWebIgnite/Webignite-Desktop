using System.Security.Cryptography;
using Webignite.Core.Documents;

namespace Webignite.Tests;

/// <summary>The rules behind numbers from the sync server, with no server: they run on every date in the dates check too.</summary>
public sealed class SharedNumberRuleTests
{
    [Fact]
    public void The_list_name_is_locked_and_the_number_keeps_its_prefix_and_zeros()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var ask = SharedNumbers.For(SharedNumbers.Invoices, null, " INV-0042 ", "0193d2c1a7b84e6f9c3a5b7d1e2f4a6c", key)!;
        Assert.Equal("INV-", ask.Prefix);
        Assert.Equal(42, ask.AtLeast);
        Assert.Equal("INV-0043", ask.Write(43));
        Assert.Equal("INV-12345", ask.Write(12345));
        Assert.Equal("0193d2c1a7b84e6f9c3a5b7d1e2f4a6c", ask.For);
        Assert.DoesNotContain("INV", ask.List, StringComparison.OrdinalIgnoreCase);

        // Every PC with the workspace key names a list alike, whatever the prefix's case; anything else is another list.
        Assert.Equal(ask.List, SharedNumbers.ListName(SharedNumbers.Invoices, null, "inv-", key));
        Assert.NotEqual(ask.List, SharedNumbers.ListName(SharedNumbers.Quotes, null, "INV-", key));
        Assert.NotEqual(ask.List, SharedNumbers.ListName(SharedNumbers.Invoices, "northfield", "INV-", key));
        Assert.NotEqual(ask.List, SharedNumbers.ListName(SharedNumbers.Invoices, null, "INV-", RandomNumberGenerator.GetBytes(32)));

        Assert.Null(SharedNumbers.For(SharedNumbers.Invoices, null, "DRAFT", "doc", key));
        Assert.Null(SharedNumbers.For(SharedNumbers.Invoices, null, "INV-0", "doc", key));
        Assert.Matches("^[0-9a-f]{40}$", SharedNumbers.Named("not a name the server takes!"));
    }

    [Fact]
    public void A_number_given_by_the_server_is_the_one_used_whatever_was_typed()
    {
        var made = Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, 1000m))));
        var draft = made with { Document = made.Document with { Number = "MINE-1" } };
        var issued = OwnInvoicing.Issue(draft, [draft], DateTimeOffset.UnixEpoch, given: "INV-0043")!;
        Assert.Equal("INV-0043", issued.Own!.Number);
        Assert.Equal("INV-0043", issued.Document.Number);
        Assert.Equal("MINE-1", OwnInvoicing.Issue(draft, [draft], DateTimeOffset.UnixEpoch)!.Own!.Number);

        var credited = OwnInvoicing.Credit(issued, 100m, null, new DateOnly(2026, 12, 5), [issued], DateTimeOffset.UnixEpoch, given: "CN-0009")!;
        Assert.Equal("CN-0009", credited.Own!.Credits.Single().Number);
        Assert.Equal($"{draft.Id}-credit-2", SharedNumbers.CreditFor(credited));
    }
}
