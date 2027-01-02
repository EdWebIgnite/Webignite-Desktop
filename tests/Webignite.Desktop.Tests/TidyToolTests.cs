using Webignite.Core.Clients;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Folder tidy-up as the person uses it: what it suggests, that nothing moves without a yes, and Undo.</summary>
public sealed class TidyToolTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-tidy-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Loose => Path.Combine(root, "Downloads");

    private string Put(string name)
    {
        Directory.CreateDirectory(Loose);
        var path = Path.Combine(Loose, name);
        File.WriteAllText(path, name);
        File.SetLastWriteTime(path, DateTime.Now.AddDays(-2));
        return path;
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

    private static async Task Ready(TidyToolViewModel tool)
    {
        for (var i = 0; i < 200 && (tool.IsBusy || tool.Summary.Length == 0); i++)
            await Task.Delay(20);
        Assert.False(tool.IsBusy);
    }

    [Fact]
    public Task Files_go_to_the_clients_folder_after_a_yes_and_come_back() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var theirs = Folder("Trimax");
        app.Store.SaveClient(new Client { Id = "c", Name = "Lindiwe Dube", Company = "Trimax", Folder = theirs });
        var (logo, other) = (Put("Trimax logo.png"), Put("holiday.jpg"));
        using var tool = new TidyToolViewModel(app.Services);
        tool.StartTidy(Loose);
        await Ready(tool);

        Assert.Equal("2 files, 1 with a place to go.", tool.Summary);
        Assert.Equal(["Trimax logo.png", "holiday.jpg"], tool.Files.Select(f => f.Name));
        Assert.True(tool.Files[0].IsTicked);
        Assert.False(tool.Files[1].IsTicked);
        Assert.True(File.Exists(logo));

        Assert.Equal("Move 1 file", tool.MoveText);
        await tool.MoveCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(theirs, "Trimax logo.png")));
        Assert.False(File.Exists(logo));
        Assert.True(File.Exists(other));
        Assert.Equal("holiday.jpg", Assert.Single(tool.Files).Name);

        await tool.UndoMoveCommand.ExecuteAsync(null);
        Assert.True(File.Exists(logo));
        Assert.False(tool.CanUndoMove);
        Assert.Equal(2, tool.Files.Count);
    });

    [Fact]
    public Task A_folder_picked_once_can_be_remembered_for_files_like_it() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var bank = Folder("Bank");
        Put("Statement 2026-10.pdf");
        Put("Statement 2026-11.pdf");
        Put("letter.docx");
        using var tool = new TidyToolViewModel(app.Services);
        tool.StartTidy(Loose);
        await Ready(tool);
        Assert.False(tool.MoveCommand.CanExecute(null));

        var first = tool.Files.First(f => f.Name.StartsWith("Statement", StringComparison.Ordinal));
        first.Pick(bank);
        Assert.Equal("Move 1 file", tool.MoveText);
        Assert.True(first.CanRemember);
        first.RememberCommand.Execute(null);
        Assert.Equal("Move 2 files", tool.MoveText);
        Assert.Equal("PDFs with \"Statement\" in the name", Assert.Single(tool.Rules).Text);

        // The next time it is suggested straight away, and a rule whose folder is gone suggests nothing.
        using var again = new TidyToolViewModel(app.Services);
        again.Start();
        await Ready(again);
        Assert.Equal(Loose, again.TidyFolder);
        Assert.Equal(2, again.Files.Count(f => f.IsTicked));
        Directory.Delete(bank);
        await again.LookCommand.ExecuteAsync(null);
        Assert.DoesNotContain(again.Files, f => f.HasPlace);

        again.Rules[0].RemoveCommand.Execute(null);
        Assert.Empty(app.Services.Settings.Tidy.Rules);
    });

    [Fact]
    public Task A_rule_typed_in_needs_a_folder_and_something_to_go_by() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var tool = new TidyToolViewModel(app.Services);
        tool.RuleWords = "invoice";
        tool.AddRuleCommand.Execute(null);
        Assert.Equal("Pick the folder they go to.", tool.RuleProblem);
        tool.RuleFolder = Folder("Invoices");
        tool.AddRuleCommand.Execute(null);
        Assert.Equal("", tool.RuleProblem);
        Assert.Equal("", tool.RuleWords);
        Assert.Single(tool.Rules);

        tool.StartTidy(Path.Combine(root, "nowhere"));
        await Ready(tool);
        Assert.True(tool.IsProblem);
    });
}
