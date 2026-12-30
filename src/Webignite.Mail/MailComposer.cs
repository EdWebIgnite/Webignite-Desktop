using MimeKit;
using MimeKit.Utils;
using Webignite.Core.Mail;

namespace Webignite.Mail;

/// <summary>Builds the message that goes out, and reads a saved draft back into something editable.</summary>
public static partial class MailComposer
{
    /// <summary>
    /// Header on a draft that marks the part that was typed, so a reopened one doesn't quote the quote. Taken off when the
    /// mail is sent.
    /// </summary>
    public const string QuoteHeader = "X-Webignite-Quote";

    /// <summary>Header on drafts that Claude or ChatGPT saved, so the app can say who wrote it.</summary>
    public const string DraftedByHeader = "X-Webignite-Drafted-By";

    /// <summary>
    /// Header on an assistant's draft once the person has changed and saved it: Claude or ChatGPT saving the same mail
    /// again then puts theirs beside it rather than replacing what the person wrote.
    /// </summary>
    public const string EditedHeader = "X-Webignite-Edited";

    /// <summary>
    /// Header on a draft of the mail that takes a quote or invoice to the client, kept from the phone: the document's
    /// id, so it is marked emailed when the draft is sent later. Taken off when the mail is sent.
    /// </summary>
    public const string DocumentHeader = "X-Webignite-Document";

    /// <summary>The quote or invoice a draft is the mail for (its <see cref="DocumentHeader"/>); null for any other. Reads only the headers.</summary>
    public static string? DocumentOf(byte[] mime)
    {
        try
        {
            using var stream = new MemoryStream(mime, writable: false);
            return HeaderList.Load(stream)[DocumentHeader] is { Length: > 0 } id ? id.Trim() : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Claude or ChatGPT, when one of them drafted this mail (its <see cref="DraftedByHeader"/>); null otherwise. Reads
    /// only the headers.
    /// </summary>
    public static string? DraftedByOf(byte[] mime)
    {
        try
        {
            using var stream = new MemoryStream(mime, writable: false);
            var headers = HeaderList.Load(stream);
            return headers[DraftedByHeader] is { Length: > 0 } who ? who.Trim() : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <param name="files">Files to attach as they are, beside the mail's own attachments: those Claude or ChatGPT put on a draft.</param>
    public static MimeMessage Build(OutgoingMail mail, MailAccount from, byte[]? source = null, IReadOnlyList<(string Name, byte[] Data)>? files = null)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(string.IsNullOrWhiteSpace(from.DisplayName) ? null : from.DisplayName, from.Address));
        message.To.AddRange(Boxes(mail.To));
        message.Cc.AddRange(Boxes(mail.Cc));
        message.Bcc.AddRange(Boxes(mail.Bcc));
        message.ReplyTo.AddRange(Boxes(mail.ReplyTo));
        message.Subject = mail.Subject.Trim();
        message.Date = DateTimeOffset.Now;
        message.MessageId = MimeUtils.GenerateMessageId(from.Address.Split('@')[^1]);
        if (mail.InReplyTo is { Length: > 0 } inReplyTo)
            message.InReplyTo = inReplyTo;
        foreach (var reference in mail.References)
            message.References.Add(reference);
        if (mail.Quote is not null)
            message.Headers.Add(QuoteHeader, mail.Quote.IsForward ? "forward" : "reply");

        var builder = new BodyBuilder { TextBody = Replies.TextPart(mail) };
        string? imageId = null;
        foreach (var picture in mail.Layout is { } layout ? [.. mail.Images, .. layout.Images] : mail.Images)
        {
            var part = builder.LinkedResources.Add(picture.ContentId + Extension(picture.ContentType), picture.Data, ContentType.Parse(picture.ContentType));
            part.ContentId = picture.ContentId;
        }
        // Mail written in the editor carries its signature picture in its own HTML.
        if (mail.Html is null && SignatureImages.Belongs(from, mail.Body))
        {
            var image = builder.LinkedResources.Add("signature" + (from.SignatureImageType == "image/png" ? ".png" : from.SignatureImageType == "image/gif" ? ".gif" : ".jpg"),
                from.SignatureImage!, ContentType.Parse(from.SignatureImageType ?? "image/png"));
            image.ContentId = imageId = MimeUtils.GenerateMessageId();
        }
        builder.HtmlBody = LinkPictures(Replies.HtmlPart(mail, imageId), builder);
        var original = source is null ? null : MailReader.Files(MailReader.Parse(source));
        foreach (var attachment in mail.Attachments)
        {
            if (attachment.FilePath is { } path)
                builder.Attachments.Add(attachment.FileName, File.ReadAllBytes(path));
            else if (attachment.SourceIndex is { } index && original is not null && index < original.Count)
                builder.Attachments.Add(Copy(original[index]));
        }
        foreach (var (name, data) in files ?? [])
            builder.Attachments.Add(name, data);
        message.Body = builder.ToMessageBody();
        if (mail.CalendarAnswer is { Length: > 0 } answer)
            AddAnswer(message, answer);
        return message;
    }

    // The answer to an invite is one more form of the mail's words, where Outlook and Google look for it.
    private static void AddAnswer(MimeMessage message, string answer)
    {
        var part = new TextPart("calendar") { Text = answer };
        part.ContentType.Parameters.Add("method", "REPLY");
        if ((message.Body as MultipartAlternative ?? (message.Body as Multipart)?.FirstOrDefault() as MultipartAlternative) is { } forms)
            forms.Add(part);
        else
            message.Body = new MultipartAlternative { message.Body!, part };
    }

    // The answer to an invite in a draft, so finishing it later still answers.
    private static string? AnswerIn(MimeMessage draft) =>
        draft.BodyParts.OfType<TextPart>().FirstOrDefault(p => p.ContentType.IsMimeType("text", "calendar") && !p.IsAttachment
            && string.Equals(p.ContentType.Parameters["method"], "REPLY", StringComparison.OrdinalIgnoreCase))?.Text;

    /// <summary>
    /// Pictures written into the HTML as data: addresses (those in a quoted or forwarded mail, as the reader shows
    /// them) go with the mail as linked pictures instead, since Gmail and Outlook don't show data: pictures.
    /// </summary>
    internal static string LinkPictures(string? html, BodyBuilder builder)
    {
        if (string.IsNullOrEmpty(html) || !html.Contains("data:image/", StringComparison.OrdinalIgnoreCase))
            return html ?? "";
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        return DataPicture().Replace(html, m =>
        {
            var data = m.Groups["data"].Value;
            if (seen.TryGetValue(data, out var known))
                return "cid:" + known;
            byte[] bytes;
            try { bytes = Convert.FromBase64String(data); }
            catch (FormatException) { return m.Value; }
            var type = m.Groups["type"].Value.ToLowerInvariant();
            var id = MimeUtils.GenerateMessageId();
            var part = builder.LinkedResources.Add("picture" + seen.Count + Extension(type), bytes, ContentType.Parse(type));
            part.ContentId = id;
            seen[data] = id;
            return "cid:" + id;
        });
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"data:(?<type>image/[a-z0-9.+-]+);base64,(?<data>[A-Za-z0-9+/=]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex DataPicture();

    public static byte[] ToBytes(MimeMessage message)
    {
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        return stream.ToArray();
    }

    /// <summary>A reply or reply all to a message, ready to type into.</summary>
    public static OutgoingMail Reply(byte[] mime, MailAccount account, IReadOnlyCollection<string> myAddresses, bool all)
    {
        var original = MailReader.Parse(mime);
        var from = MailService.People(original.From) is [var first, ..] ? first : null;
        var (to, cc) = Replies.Recipients(from, MailService.People(original.ReplyTo), MailService.People(original.To),
            MailService.People(original.Cc), myAddresses, all);
        var body = MailReader.Read(mime, allowRemoteImages: true);
        return new OutgoingMail
        {
            AccountId = account.Id,
            To = to,
            Cc = cc,
            Subject = MailText.ReplySubject(original.Subject ?? ""),
            Body = "",
            Quote = new Quoted(Replies.Header(from, original.Date), body.Text, body.Html, IsForward: false),
            InReplyTo = original.MessageId,
            References = Replies.References(original.References, original.MessageId),
        };
    }

    /// <summary>A forward, carrying the original attachments along.</summary>
    public static OutgoingMail Forward(byte[] mime, MailAccount account)
    {
        var original = MailReader.Parse(mime);
        var from = MailService.People(original.From) is [var first, ..] ? first : null;
        var body = MailReader.Read(mime, allowRemoteImages: true);
        return new OutgoingMail
        {
            AccountId = account.Id,
            Subject = MailText.ForwardSubject(original.Subject ?? ""),
            Body = "",
            Quote = new Quoted(Replies.ForwardHeader(from, MailService.People(original.To), original.Date, original.Subject ?? ""),
                body.Text, body.Html, IsForward: true),
            Attachments = body.Attachments.Select(a => new OutgoingAttachment(a.FileName, a.Size, SourceIndex: a.Index)).ToList(),
        };
    }

    private static string Extension(string type) => type switch
    {
        "image/png" => ".png",
        "image/gif" => ".gif",
        "image/jpeg" => ".jpg",
        "image/webp" => ".webp",
        _ => "",
    };

    /// <summary>
    /// Opens a saved draft for editing. Drafts made here keep the typed text apart from the quote; drafts
    /// made elsewhere (by Claude, ChatGPT or another mail program) come back as one block of text.
    /// </summary>
    public static OutgoingMail FromDraft(byte[] mime, MailAccount account, uint uid)
    {
        var draft = MailReader.Parse(mime);
        var text = MailReader.Text(draft).Replace("\r", "");
        Quoted? quote = null;
        if (draft.Headers[QuoteHeader] is { } kind)
        {
            // The quote starts at the line "On ... wrote:" or the forward marker. Keep it as plain text.
            var marker = kind == "forward" ? text.IndexOf("---------- Forwarded message", StringComparison.Ordinal) : FindReplyHeader(text);
            if (marker > 0)
            {
                var rest = text[marker..];
                var newline = kind == "forward" ? IndexOfNth(rest, '\n', 5) : rest.IndexOf('\n');
                var header = newline > 0 ? rest[..newline] : rest;
                var quoted = newline > 0 ? rest[(newline + 1)..] : "";
                if (kind != "forward")
                    quoted = string.Join('\n', quoted.Split('\n').Select(l => l.StartsWith("> ", StringComparison.Ordinal) ? l[2..] : l == ">" ? "" : l));
                quote = new Quoted(header, quoted.TrimEnd(), QuotedHtml(draft, kind == "forward"), kind == "forward");
                text = text[..marker].TrimEnd();
            }
        }
        var (html, images) = Written(draft);
        return new OutgoingMail
        {
            AccountId = account.Id,
            To = MailService.People(draft.To),
            Cc = MailService.People(draft.Cc),
            Bcc = MailService.People(draft.Bcc),
            ReplyTo = MailService.People(draft.ReplyTo),
            Subject = draft.Subject ?? "",
            Body = text,
            Html = html,
            Images = images,
            Quote = quote,
            InReplyTo = draft.InReplyTo,
            References = draft.References.ToList(),
            Attachments = MailReader.Attachments(draft).Select(a => new OutgoingAttachment(a.FileName, a.Size, SourceIndex: a.Index)).ToList(),
            DraftUid = uid,
            CalendarAnswer = AnswerIn(draft),
            DraftedBy = draft.Headers[DraftedByHeader] is { Length: > 0 } who ? who : null,
        };
    }

    /// <summary>The editor's own HTML from a draft made here, with its pictures; nothing for drafts made elsewhere.</summary>
    private static (string? Html, IReadOnlyList<InlineImage> Images) Written(MimeMessage draft)
    {
        if (draft.HtmlBody is not { } html)
            return (null, []);
        var (start, end) = Typed(html, Replies.BodyClass);
        if (start < 0)
            return (null, []);
        var inner = html[start..end];
        var shown = MailReader.PicturesIn(inner);
        var images = draft.BodyParts.OfType<MimePart>()
            .Where(p => p.ContentId is { Length: > 0 } && p.Content is not null && shown.Contains(p.ContentId))
            .Select(p =>
            {
                using var bytes = new MemoryStream();
                p.Content!.DecodeTo(bytes);
                return new InlineImage(p.ContentId!, bytes.ToArray(), p.ContentType.MimeType);
            })
            .ToList();
        return (inner, images);
    }

    /// <summary>
    /// The earlier mail in a draft made here, laid out as it was and with its pictures, so finishing the draft later
    /// quotes it as it would have at once. Null when the draft was changed elsewhere; its plain text is used then.
    /// </summary>
    private static string? QuotedHtml(MimeMessage draft, bool forward)
    {
        if (draft.HtmlBody is not { } html)
            return null;
        // Written in the editor, or as plain words (on the phone): either way the earlier mail follows the typed part.
        var end = Typed(html, Replies.BodyClass) is (>= 0, var editor) ? editor : Typed(html, Replies.TypedClass).End;
        if (end < 0)
            return null;
        const string headerOpen = "<br><div>", close = "</div>";
        var rest = html[(end + close.Length)..].Trim();
        if (!rest.StartsWith(headerOpen, StringComparison.Ordinal))
            return null;
        rest = rest[(rest.IndexOf(close, StringComparison.Ordinal) + close.Length)..];
        var (open, shut) = forward ? ("<div>", "</div></div>") : (Replies.QuoteOpen, "</blockquote></div>");
        return rest.StartsWith(open, StringComparison.Ordinal) && rest.EndsWith(shut, StringComparison.Ordinal) && rest.Length >= open.Length + shut.Length
            ? MailHtml.Sanitise(MailReader.InlineImages(draft, rest[open.Length..^shut.Length]), allowRemoteImages: true)
            : null;
    }

    // Where the typed part of a draft's HTML starts and ends, or (-1, -1) when the draft wasn't made here.
    private static (int Start, int End) Typed(string html, string marked)
    {
        var marker = $"<div class=\"{marked}\">";
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
            return (-1, -1);
        start += marker.Length;
        // The matching </div>: count the divs opened and closed inside.
        var depth = 1;
        var at = start;
        while (depth > 0)
        {
            var open = html.IndexOf("<div", at, StringComparison.OrdinalIgnoreCase);
            var close = html.IndexOf("</div>", at, StringComparison.OrdinalIgnoreCase);
            if (close < 0)
                return (-1, -1);
            if (open >= 0 && open < close)
            {
                depth++;
                at = open + 4;
            }
            else
            {
                depth--;
                at = close + 6;
            }
        }
        return (start, at - 6);
    }

    private static int FindReplyHeader(string text)
    {
        var lines = text.Split('\n');
        var position = 0;
        foreach (var line in lines)
        {
            if (line.StartsWith("On ", StringComparison.Ordinal) && line.TrimEnd().EndsWith("wrote:", StringComparison.Ordinal))
                return position;
            position += line.Length + 1;
        }
        return -1;
    }

    private static int IndexOfNth(string text, char c, int n)
    {
        var index = -1;
        for (var i = 0; i < n; i++)
        {
            index = text.IndexOf(c, index + 1);
            if (index < 0)
                return -1;
        }
        return index;
    }

    private static IEnumerable<MailboxAddress> Boxes(IEnumerable<MailPerson> people) =>
        people.Select(p => new MailboxAddress(p.Name, p.Address));

    private static MimeEntity Copy(MimeEntity entity)
    {
        using var stream = new MemoryStream();
        entity.WriteTo(stream);
        stream.Position = 0;
        return MimeEntity.Load(stream);
    }
}
