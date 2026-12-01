namespace Webignite.Data;

public static class DataPaths
{
    public const string EnvironmentVariable = "WEBIGNITE_DATA_DIR";

    /// <summary>The file beside the real data that says the app opens on the demo instead.</summary>
    public const string DemoMarker = "demo.on";

    /// <summary>The demo's own folder, inside the real one, so the two never mix.</summary>
    public const string DemoFolder = "Demo";

    /// <summary>%LOCALAPPDATA%\Webignite, unless WEBIGNITE_DATA_DIR says otherwise: where the real data is.</summary>
    public static string Home() =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Webignite");

    /// <summary>Where this run keeps its data: the demo's folder while demo data is switched on, else <see cref="Home"/>.</summary>
    public static string Root() => IsDemo() ? Path.Combine(Home(), DemoFolder) : Home();

    /// <summary>
    /// Whether the app opens on demo data. Never when WEBIGNITE_DATA_DIR is set, as tests and the screenshot tool
    /// point it at a folder of their own.
    /// </summary>
    public static bool IsDemo() =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) is not { Length: > 0 }
        && File.Exists(Path.Combine(Home(), DemoMarker));

    /// <summary>Switches demo data on or off for the next start. The real data is never touched either way.</summary>
    public static void UseDemo(bool on)
    {
        var marker = Path.Combine(Home(), DemoMarker);
        if (on)
        {
            Directory.CreateDirectory(Home());
            File.WriteAllText(marker, "Webignite opens on demo data while this file is here.");
        }
        else if (File.Exists(marker))
        {
            File.Delete(marker);
        }
    }
}
