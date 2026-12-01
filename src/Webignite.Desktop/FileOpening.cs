using Webignite.Core.Files;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// Opening a file kept with something (a bill, a receipt, a trip leg's ticket) where it reads best: a PDF in the PDF
/// tools, a picture in Webignite's own viewer, anything else in its own program. A file that is gone says so.
/// </summary>
public static class FileOpening
{
    public static void Open(AppServices services, string? path, string name)
    {
        if (path is null || !File.Exists(path))
        {
            services.ShowNote?.Invoke("File not found", $"{name} isn't on this PC any more. It may have been moved or deleted.", null);
            return;
        }
        if (FileKinds.IsPdf(path))
            services.Go.Pdf([path]);
        else if (FileKinds.IsPicture(path))
            services.Go.Picture(path);
        else
        {
            try
            {
                AppServices.OpenFile(path);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                AppLog.Write("Opening a kept file", e);
                services.ShowNote?.Invoke("Couldn't open it", $"{name}: {e.Message}", () => services.Go.ShowFile(path));
            }
        }
    }
}
