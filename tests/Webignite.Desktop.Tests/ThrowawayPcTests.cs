using Webignite.Data;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.Tests;

/// <summary>
/// The tests can be run on a PC Ignis is used on: they never see its saved passwords, sign-ins, backups or files.
/// Run on a real one, they once put their own password in place of the backup password (<see cref="ThrowawayPc"/>).
/// </summary>
public sealed class ThrowawayPcTests
{
    private static bool InTemp(string? path) =>
        path is not null && Path.GetFullPath(path).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public Task Passwords_and_sign_ins_are_kept_in_memory_only() => Ui.Run(() =>
    {
        using var app = new TestApp();
        // Made the way the app makes them, with nothing handed in. It shares the test's store, which the test app closes.
        var services = new AppServices(app.Store);
        Assert.IsType<MemorySecretStore>(services.Secrets);
        Assert.IsType<MemoryTokenStore>(services.TokenStore);
        Assert.IsType<MemorySecretStore>(app.Services.Secrets);
        Assert.IsType<MemorySecretStore>(SecretStores.ForThisComputer());
        Assert.False(services.HasBackupPassword);
        Assert.False(services.Account.IsSignedIn);
        // What one test saves, the next doesn't find.
        app.Services.Secrets.Write(AppServices.BackupPasswordName, "karoo rooibos");
        Assert.Null(SecretStores.ForThisComputer().Read(AppServices.BackupPasswordName));
    });

    [Fact]
    public Task A_backup_with_no_folder_picked_goes_to_the_throwaway_place() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Assert.True(InTemp(app.Services.BackupFolder), app.Services.BackupFolder);
        app.Services.Secrets.Write(AppServices.BackupPasswordName, "karoo rooibos");
        Assert.True((await app.Services.TryBackUpAsync(now: true)).Made);
        Assert.Single(Directory.EnumerateFiles(app.Services.BackupFolder));
        Directory.Delete(app.Services.BackupFolder, recursive: true);
    });

    [Fact]
    public Task Folders_logs_and_other_programs_settings_are_throwaway_too() => Ui.Run(() =>
    {
        string data;
        using (var app = new TestApp())
        {
            data = DataPaths.Home();
            Assert.True(InTemp(data));
            Assert.Null(FileOps.ClientRoot(app.Services.Settings.Files));
            Assert.True(InTemp(new MarkupViewModel(app.Services).ScreenshotsFolder()));
        }
        // Between tests, when work left over from the last one may still log a problem.
        Assert.NotEqual(data, DataPaths.Home());
        Assert.True(InTemp(DataPaths.Home()));
        Assert.True(InTemp(AppLog.Folder));
        Assert.True(InTemp(AppServices.DownloadsFolder()));
        Assert.Null(OwnPlaces.OneDrive());
        Assert.All(FileOps.UsualFolders(), f => Assert.True(InTemp(f.Path), f.Path));
        Assert.All(AssistantSetup.ClaudeConfigPaths(), p => Assert.True(InTemp(p), p));
    });
}
