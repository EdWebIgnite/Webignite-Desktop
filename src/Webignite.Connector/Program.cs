using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Connector;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

// The connector Claude Desktop starts to reach Webignite. It talks over stdin and stdout, so nothing
// else may be written to stdout: logs go to stderr.
var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton(_ => LocalStore.OpenDefault());
builder.Services.AddSingleton<ISecretStore>(_ => SecretStores.ForThisComputer());
builder.Services.AddSingleton(sp => new MailService(sp.GetRequiredService<LocalStore>(), sp.GetRequiredService<ISecretStore>()));
builder.Services.AddSingleton(sp => new AssistantDocuments(sp.GetRequiredService<LocalStore>()));
builder.Services.AddSingleton(sp => new AssistantTasks(sp.GetRequiredService<LocalStore>()));
builder.Services.AddSingleton(sp => new AssistantPlanner(sp.GetRequiredService<LocalStore>()));
builder.Services.AddSingleton(sp => new AssistantBusiness(sp.GetRequiredService<LocalStore>()));
builder.Services.AddSingleton(sp => new AssistantPa(sp.GetRequiredService<LocalStore>()));
builder.Services.AddSingleton(sp => new AssistantTools(sp.GetRequiredService<LocalStore>(), sp.GetRequiredService<MailService>(), files: new FileHelp()));

// The instructions name the person whose PC this is, as Settings has it.
builder.Services.AddOptions<McpServerOptions>().Configure<IServiceProvider>((options, services) =>
{
    options.ServerInfo = new Implementation { Name = "webignite", Title = "Ignis", Version = "1.0.0" };
    options.ServerInstructions = Instructions.For(OperatingSystem.IsMacOS() ? NameIfSoon(services) : Name(services));
});

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    // A feature switched off in Settings, Features leaves its tools out, and so do the personal assistant tools while
    // they're off on this PC: the switches are read each time, so one turned off while Claude or ChatGPT is connected
    // is left out of the next list and refused if called.
    .WithRequestFilters(filters =>
    {
        filters.AddListToolsFilter(next => async (request, cancel) =>
        {
            var result = await next(request, cancel);
            var features = Features(request.Services);
            var pa = PaOn(request.Services);
            result.Tools = [.. result.Tools.Where(t => FeatureCatalogue.OffersTool(features, t.Name) && PaSwitch.OffersTool(pa, t.Name))];
            return result;
        });
        filters.AddCallToolFilter(next => async (request, cancel) =>
            request.Params is { } call && !FeatureCatalogue.OffersTool(Features(request.Services), call.Name)
                ? throw new McpException($"{call.Name} isn't available: its feature is switched off in Ignis (Settings, Features).")
                : request.Params is { } pa && !PaSwitch.OffersTool(PaOn(request.Services), pa.Name)
                ? throw new McpException($"{pa.Name} isn't available: the personal assistant tools are off in Ignis (Settings, Features).")
                : await next(request, cancel));
    })
    .WithTools<MailTools>()
    .WithTools<DocumentTools>()
    .WithTools<TaskTools>()
    .WithTools<PlannerTools>()
    .WithTools<BusinessTools>()
    .WithTools<PaTools>();

await builder.Build().RunAsync();

static string? Name(IServiceProvider services) => services.GetRequiredService<LocalStore>().GetSetting<TeamSettings>("team")?.Me?.Name;

// A Mac may ask the person whether the connector may use Ignis's key (one from before January 2027, or a Keychain that
// is locked), and opening the data waits for the answer. Claude gives up on a connector that says nothing meanwhile, so it answers without the name. What comes
// after that needs the data (which tools are on, and the tools themselves) and waits for the yes.
static string? NameIfSoon(IServiceProvider services)
{
    var name = Task.Run(() => Name(services));
    try
    {
        return name.Wait(TimeSpan.FromSeconds(3)) ? name.Result : null;
    }
    catch (AggregateException e)
    {
        Console.Error.WriteLine($"The data couldn't be opened: {e.InnerException?.Message}");
        return null;
    }
}

static bool PaOn(IServiceProvider? services) => services?.GetService<LocalStore>()?.GetSetting<bool?>(PaSwitch.SettingName) == true;

static FeatureSettings Features(IServiceProvider? services) =>
    services?.GetService<LocalStore>()?.GetSetting<FeatureSettings>(FeatureCatalogue.SettingName) ?? new FeatureSettings();
