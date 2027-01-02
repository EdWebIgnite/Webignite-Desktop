using System.Security.Cryptography;
using Webignite.Data;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.Tests;

/// <summary>
/// The app's services over a new, empty database in a throwaway folder, with nothing that reaches the internet,
/// Xero or Windows' own password store. Each test makes its own, so no test sees another's data.
/// </summary>
public sealed class TestApp : IDisposable
{
    private readonly string? folderBefore = Environment.GetEnvironmentVariable(DataPaths.EnvironmentVariable);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-desktop-tests-").FullName;

    /// <param name="xero">Stands in for Xero's web address: the app is then signed in to it as the organisation "t1".</param>
    /// <param name="browser">Stands in for the browser the web tools draw pages with; without it there is none.</param>
    /// <param name="dns">Stands in for the name servers the DNS tools ask.</param>
    public TestApp(HttpMessageHandler? xero = null, Func<Webignite.Desktop.Web.IWebEngine?>? browser = null, Webignite.Services.DnsClient? dns = null)
    {
        // Files the app writes for itself (a PDF waiting to be mailed) go to the throwaway folder too.
        Environment.SetEnvironmentVariable(DataPaths.EnvironmentVariable, folder);
        var key = RandomNumberGenerator.GetBytes(32);
        Store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(key));
        var tokens = new MemoryTokenStore();
        Services = xero is null
            ? new AppServices(Store) { TokenStore = tokens, VaultKeySource = () => key, NewBrowser = browser ?? (() => null), Dns = dns ?? Webignite.Services.DnsClient.Default }
            : new AppServices(Store) { TokenStore = tokens, VaultKeySource = () => key, NewBrowser = browser ?? (() => null), XeroHttp = new HttpClient(xero) };
        if (xero is not null)
        {
            tokens.WriteRefreshToken("refresh");
            Services.Settings.Xero = new XeroSettings { ClientId = "abc", TenantId = "t1", TenantName = "Karoo Studio" };
        }
        Services.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off };
        AddsAtOnce(Services);
    }

    /// <summary>
    /// The New task panel, as if the person clicked Add task straight away: what it would show is what's saved, in the
    /// place it suggests. <paramref name="change"/> can change the panel first, as the person would.
    /// </summary>
    public static void AddsAtOnce(AppServices services, Action<Webignite.Desktop.ViewModels.NewTaskPart>? change = null) =>
        services.Go.NewTaskAction = (start, saved, undone) =>
        {
            var part = new Webignite.Desktop.ViewModels.NewTaskPart(services, start, undone);
            change?.Invoke(part);
            part.Save();
            if (part.Saved is { } done)
                saved?.Invoke(done);
        };

    public LocalStore Store { get; }
    public AppServices Services { get; }

    /// <summary>A saved invoice or quote with one line.</summary>
    public StoredDocument Add(DocumentKind kind, string customer, string line, decimal price, DocumentStatus status = DocumentStatus.Draft)
    {
        var document = DocumentDefaults.Complete(
            new Document
            {
                Kind = kind,
                Origin = DocumentOrigin.New,
                Customer = new Customer { Name = customer },
                Lines = [new Line { Description = line, Quantity = 1, UnitPrice = price }],
            },
            Services.Settings.Documents, DateOnly.FromDateTime(DateTime.Today));
        return Store.Save(new StoredDocument { Id = StoredDocument.NewId(), Document = document, Status = status });
    }

    public void Dispose()
    {
        Services.Dispose();
        // Back to the run's own folder, never to the real one: work still finishing would write its log there.
        Environment.SetEnvironmentVariable(DataPaths.EnvironmentVariable, folderBefore);
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // Windows can hold the database file a moment longer; the folder is in temp either way.
        }
    }
}
