using System.IO.Compression;
using Webignite.Core.Files;

namespace Webignite.Desktop.Files;

/// <summary>
/// The quick actions on right-click: turn a picture, make a web-sized copy, put files into one PDF, or zip them.
/// Each runs off the screen's thread and returns what it made. The picture and PDF libraries are read from disk
/// only when one of these is first used.
/// </summary>
public static class QuickActionRunner
{
    /// <summary>
    /// Turns pictures in their own files. Returns a copy of each as it was, for Undo: turning a photo back would save it
    /// a second time and lose a little more of it.
    /// </summary>
    public static Task<IReadOnlyList<(string Path, string Copy)>> Rotate(IReadOnlyList<string> pictures, int degrees) => Task.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory(Webignite.Services.TemporaryFiles.Pictures).FullName;
        var were = new List<(string, string)>();
        foreach (var picture in pictures)
        {
            var copy = Path.Combine(folder, $"{were.Count}{Path.GetExtension(picture)}");
            File.Copy(picture, copy);
            Webignite.Tools.PictureTools.Rotate(picture, degrees);
            were.Add((picture, copy));
        }
        return (IReadOnlyList<(string, string)>)were;
    });

    /// <summary>Web-sized copies beside the originals, as Tools' image shrinker makes them.</summary>
    public static Task<IReadOnlyList<string>> Shrink(IReadOnlyList<string> pictures) => Task.Run(() =>
    {
        var made = new List<string>();
        foreach (var picture in pictures)
        {
            var result = Webignite.Tools.ImageShrinker.Shrink(picture, new Webignite.Core.Tools.ImageJob());
            if (result.Problem is { } problem)
                throw new IOException($"{Path.GetFileName(picture)}: {problem}");
            made.Add(result.Output!);
        }
        return (IReadOnlyList<string>)made;
    });

    public static Task<string> Combine(IReadOnlyList<string> paths, string folder) => Task.Run(() =>
    {
        var output = Path.Combine(folder, FileNames.Unique("Combined.pdf", false, Names(folder)));
        Webignite.Tools.PdfMaker.Combine(paths, output);
        return output;
    });

    public static Task<string> Zip(IReadOnlyList<string> paths, string folder) => Task.Run(() =>
    {
        var name = QuickActions.ZipName([.. paths.Select(Path.GetFileName).OfType<string>()], Path.GetFileName(folder.TrimEnd('\\', '/')));
        var output = Path.Combine(folder, FileNames.Unique(name, false, Names(folder)));
        try
        {
            using var zip = ZipFile.Open(output, ZipArchiveMode.Create);
            foreach (var path in paths)
            {
                var top = Path.GetFileName(path.TrimEnd('\\', '/'));
                if (Directory.Exists(path))
                    PutFolder(zip, path, top);
                else
                    zip.CreateEntryFromFile(path, top, CompressionLevel.Optimal);
            }
        }
        catch
        {
            // Half a zip opens as a broken one, so it doesn't stay.
            File.Delete(output);
            throw;
        }
        return output;
    });

    // A folder with everything in it. An empty one gets a line of its own, as there is no file to carry its name.
    private static void PutFolder(ZipArchive zip, string folder, string name)
    {
        var empty = true;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            zip.CreateEntryFromFile(file, $"{name}/{Path.GetFileName(file)}", CompressionLevel.Optimal);
            empty = false;
        }
        foreach (var inner in Directory.EnumerateDirectories(folder))
        {
            PutFolder(zip, inner, $"{name}/{Path.GetFileName(inner)}");
            empty = false;
        }
        if (empty)
            zip.CreateEntry(name + "/");
    }

    private static List<string> Names(string folder) => [.. Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>()];
}
