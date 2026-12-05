using Webignite.Core.Documents;
using Webignite.Mail;

namespace Webignite.Connector;

/// <summary>
/// The PDF and picture libraries, for reading attachments and making quote and invoice PDFs. Only read from disk the
/// first time an assistant reads a PDF or a picture, or attaches a quote or invoice.
/// </summary>
internal sealed class FileHelp : IAssistantFileHelp
{
    public string PdfText(byte[] pdf) => Webignite.Tools.PdfText.Read(pdf);

    public (byte[] Data, string ContentType)? FitPicture(byte[] data) => Webignite.Tools.PictureTools.FitForReading(data);

    public byte[] DocumentPdf(DocumentSheet sheet) => Webignite.Tools.DocumentPdfMaker.Make(sheet);
}
