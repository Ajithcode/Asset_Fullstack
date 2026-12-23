using System.Globalization;
using System.Text.RegularExpressions;
using A360.Security;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace A360.SharedPlatform.Api.SignatureEngine.Compliance;

public sealed record PdfCopy(byte[] Content, string FileName);

/// <summary>
/// Copies to hand out: the signed document (its PDF with the completion stamp drawn on it, and the signature record at
/// the end) and a stamped document. The stored document isn't changed. Files that aren't PDFs, and protected PDFs, are
/// left as they are: the signed copy is then the signature record alone, which names the file by its SHA-256.
/// </summary>
public sealed partial class SignedCopyService(
    ElectronicSignatureRepository signatures, StampImpressionRepository impressions, StampService stamps, SignatureOptionsRepository options, DocumentRecords documents,
    DocumentVersionRepository versions, DocumentFileStore files, ILogger<SignedCopyService> logger)
{
    private const string FolderPrefix = "a360-signed-";

    /// <summary>
    /// Where a stamp goes when nobody said where: the first at the bottom right, the next ones to its left and then above,
    /// so that they don't cover each other (15 places on a page).
    /// </summary>
    internal static (double X, double Y) Place(int nth) => (0.82 - nth % 3 * 0.32, 0.82 - nth / 3 % 5 * 0.17);

    [GeneratedRegex("<svg[^>]* width=\"(?<w>\\d+)\" height=\"(?<h>\\d+)\"")]
    private static partial Regex SvgSize();

    public async Task<PdfCopy> SignedAsync(SignatureRequest request, SignatureRequestService core, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (request.Status != SignatureRequestStatus.Completed) throw PlatformException.Conflict("The signed copy is available once everyone has signed");
        var ids = request.Signers.Select(s => s.SignatureId).OfType<string>().ToHashSet();
        var signed = (await signatures.ForSubjectAsync(request.ClientId, SignatureSubjects.Query(request.Subject), cancellationToken)).Where(s => ids.Contains(s.Id)).ToList();
        var stamp = request.CompletionImpressionId is { } impressionId ? await impressions.GetVisibleAsync(impressionId, request.ClientId, cancellationToken) : null;
        if (stamp?.Status == SignatureStatus.Revoked) stamp = null;

        byte[]? pdf = null;
        string? note = null;
        if (request.Subject.Kind == SignatureSubjectKinds.Document)
        {
            var file = await core.OpenDocumentAsync(request.Id, caller, cancellationToken);
            await using var content = file.Content;
            if (IsPdf(file.Version.FileName)) pdf = await BytesAsync(content, cancellationToken);
            else note = $"{file.Version.FileName} isn't a PDF; it is kept in the Document Engine and isn't part of this copy.";
        }
        else
        {
            note = "The document isn't stored in the Document Engine, so it isn't part of this copy.";
        }

        var name = FileName(request.DocumentName ?? request.Title) + "_signed.pdf";
        var withRecord = (await options.GetAsync(request.ClientId, cancellationToken) ?? new SignatureOptions()).AuditCertificate;
        if (pdf is not null)
        {
            try
            {
                return new PdfCopy(await JoinAsync(pdf, stamp is null ? [] : [stamp], withRecord ? Record(request, signed, stamp, null) : null, cancellationToken), name);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "The PDF of {Number} could not be stamped or joined.", request.Number);
                note = "The PDF is protected or damaged and couldn't be joined; it is kept in the Document Engine.";
            }
        }

        return new PdfCopy(Record(request, signed, stamp, note), name);
    }

    /// <summary>The current version of a PDF with every valid stamp put on that version.</summary>
    public async Task<PdfCopy> StampedAsync(string documentId, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await documents.GetAsync(documentId, caller, DocumentAccessLevels.View, cancellationToken);
        var version = await versions.GetAsync(document.Id, document.CurrentVersion, cancellationToken) ?? throw PlatformException.NotFound($"{document.Code} has no file");
        if (!IsPdf(version.FileName)) throw PlatformException.Conflict($"{version.FileName} isn't a PDF, so its stamps can't be drawn on it");
        var on = (await impressions.ForSubjectAsync(caller.ClientId, new SubjectQuery(DocumentId: document.Id), cancellationToken))
            .Where(i => i.Status != SignatureStatus.Revoked && i.Subject.DocumentVersion == document.CurrentVersion).ToList();
        if (on.Count == 0) throw PlatformException.Conflict($"{version.FileName} has no stamps");
        await using var content = await files.OpenAsync(version.FileId, cancellationToken) ?? throw PlatformException.NotFound($"The file of {document.Code} is missing from storage");
        try
        {
            return new PdfCopy(await JoinAsync(await BytesAsync(content, cancellationToken), on, null, cancellationToken), FileName(version.FileName) + "_stamped.pdf");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "The stamps of {Code} could not be drawn.", document.Code);
            throw PlatformException.Conflict($"The stamps can't be drawn on {version.FileName}: it is protected or damaged, or a stamp is on a page it doesn't have");
        }
    }

    /// <summary>Refuses a page the PDF doesn't have, before it is stamped: its copies could never be made. Other files, and PDFs that can't be read, aren't checked.</summary>
    public async Task CheckPageAsync(string documentId, int page, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await documents.GetAsync(documentId, caller, DocumentAccessLevels.View, cancellationToken);
        var version = await versions.GetAsync(document.Id, document.CurrentVersion, cancellationToken);
        if (page <= 1 || version is null || !IsPdf(version.FileName) || await files.OpenAsync(version.FileId, cancellationToken) is not { } opened) return;
        await using var content = opened;
        try
        {
            await JoinAsync(await BytesAsync(content, cancellationToken), [], null, cancellationToken, page);
        }
        catch (Exception exception) when (IsNoSuchPage(exception))
        {
            throw PlatformException.Invalid($"{version.FileName} has no page {page}");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "The pages of {Code} could not be counted.", document.Code);
        }
    }

    private static bool IsNoSuchPage(Exception exception) => exception.Message.Contains("out of range", StringComparison.OrdinalIgnoreCase);

    private async Task<byte[]> JoinAsync(byte[] pdf, IReadOnlyList<StampImpression> on, byte[]? record, CancellationToken cancellationToken, int lastPage = 1)
    {
        // The PDF library works on files; they live in their own folder only for this call.
        RemoveLeftFolders();
        var folder = Directory.CreateTempSubdirectory(FolderPrefix);
        try
        {
            string At(string name) => Path.Combine(folder.FullName, name);
            await File.WriteAllBytesAsync(At("in.pdf"), pdf, cancellationToken);
            // Repaired on its own first: after a repair the library keeps the other files it was given open.
            try
            {
                DocumentOperation.LoadFile(At("in.pdf")).Save(At("clean.pdf"));
            }
            catch (Exception exception) when (exception.Message.Contains("operation succeeded with warnings", StringComparison.Ordinal) && File.Exists(At("clean.pdf")))
            {
                // Small faults, common in PDFs of older programs; the copy is complete.
                logger.LogInformation("A PDF was repaired while making a copy: {Message}", exception.Message);
            }

            // Pages that aren't there are found before any stamp is opened, for the same reason.
            lastPage = Math.Max(lastPage, on.Select(s => s.Page ?? 1).DefaultIfEmpty(1).Max());
            if (lastPage > 1) DocumentOperation.LoadFile(At("clean.pdf")).TakePages(lastPage.ToString(CultureInfo.InvariantCulture)).Save(At("page.pdf"));

            var work = DocumentOperation.LoadFile(At("clean.pdf"));
            var unplaced = new Dictionary<int, int>();
            foreach (var (stamp, index) in on.Select((s, i) => (s, i)))
            {
                var (x, y) = (stamp.X, stamp.Y);
                if (x is null || y is null)
                {
                    var nth = unplaced.GetValueOrDefault(stamp.Page ?? 1);
                    unplaced[stamp.Page ?? 1] = nth + 1;
                    (x, y) = Place(nth);
                }

                await File.WriteAllBytesAsync(At($"stamp{index}.pdf"), Layer(await stamps.SvgAsync(stamp, cancellationToken), x.Value, y.Value), cancellationToken);
                work = work.OverlayFile(new DocumentOperation.LayerConfiguration
                {
                    FilePath = At($"stamp{index}.pdf"), TargetPages = (stamp.Page ?? 1).ToString(CultureInfo.InvariantCulture)
                });
            }

            if (record is not null)
            {
                await File.WriteAllBytesAsync(At("record.pdf"), record, cancellationToken);
                work = work.MergeFile(At("record.pdf"));
            }

            work.Save(At("out.pdf"));
            return await File.ReadAllBytesAsync(At("out.pdf"), cancellationToken);
        }
        finally
        {
            try
            {
                folder.Delete(true);
            }
            catch (IOException exception)
            {
                logger.LogWarning(exception, "Temporary folder {Folder} could not be removed.", folder.FullName);
            }
        }
    }

    /// <summary>After a refusal the library can keep a file open (Windows), so its folder can only be removed later.</summary>
    private static void RemoveLeftFolders()
    {
        foreach (var left in Directory.EnumerateDirectories(Path.GetTempPath(), FolderPrefix + "*"))
        {
            try
            {
                if (Directory.GetCreationTimeUtc(left) < DateTime.UtcNow.AddHours(-1)) Directory.Delete(left, true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Still open, or being removed by another call: the next one tries again.
            }
        }
    }

    /// <summary>A clear page with the stamp, its middle at x, y (share of the page).</summary>
    private static byte[] Layer(string svg, double x, double y)
    {
        var size = SvgSize().Match(svg);
        var (w, h) = size.Success ? (float.Parse(size.Groups["w"].Value, CultureInfo.InvariantCulture), float.Parse(size.Groups["h"].Value, CultureInfo.InvariantCulture)) : (300f, 120f);
        var scale = Math.Min(170f / w, 130f / h);
        (w, h) = (w * scale, h * scale);
        var page = PageSizes.A4;
        var left = Math.Clamp((float)x * page.Width - w / 2, 0, page.Width - w - 1);
        var top = Math.Clamp((float)y * page.Height - h / 2, 0, page.Height - h - 1);
        return Document.Create(d => d.Page(p =>
        {
            p.Size(page);
            p.PageColor(Colors.Transparent);
            p.Content().PaddingLeft(left).PaddingTop(top).Width(w).Height(h).Svg(svg);
        })).GeneratePdf();
    }

    /// <summary>The signature record: what was signed, by whom, when, and how it can be checked.</summary>
    private static byte[] Record(SignatureRequest request, IReadOnlyList<ElectronicSignature> signed, StampImpression? stamp, string? note)
    {
        static string Time(DateTime? at) => at is { } t ? t.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC" : "";
        return Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.A4);
            p.Margin(40);
            p.DefaultTextStyle(t => t.FontSize(9.5f));
            p.Header().PaddingBottom(12).Column(c =>
            {
                c.Item().Text("Signature record").FontSize(18).Bold();
                c.Item().Text($"{request.Number} · {request.Title}").FontSize(11);
            });
            p.Content().Column(c =>
            {
                c.Spacing(12);
                if (note is not null) c.Item().Background(Colors.Grey.Lighten4).Padding(8).Text(note);
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(x => { x.ConstantColumn(120); x.RelativeColumn(); });
                    void Row(string label, string? value)
                    {
                        if (string.IsNullOrWhiteSpace(value)) return;
                        t.Cell().PaddingVertical(2).Text(label).SemiBold();
                        t.Cell().PaddingVertical(2).Text(value);
                    }

                    Row("Document", request.DocumentName ?? request.Subject.Title);
                    Row("Document Engine", request.Subject.DocumentCode is { } code ? $"{code}, version {request.Subject.DocumentVersion}" : null);
                    Row("Related record", request.RelatedRecord?.Display);
                    Row("Requested by", $"{request.RequestedBy}, {Time(request.SentAt ?? request.RequestedAt)}");
                    Row("Completed", Time(request.ClosedAt));
                    Row("Content SHA-256", request.Subject.ContentBound ? request.Subject.ContentHash : "Not recorded: only the document's name was given");
                    Row("Stamp", stamp is null ? null : $"{stamp.Text} ({stamp.Number}), {Time(stamp.AppliedAt)}");
                });
                c.Item().Text("Signatures").FontSize(12).Bold();
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(x => { x.RelativeColumn(2); x.RelativeColumn(2); x.RelativeColumn(1.4f); x.RelativeColumn(1.8f); x.RelativeColumn(1.6f); });
                    foreach (var head in new[] { "Signed by", "As", "Meaning", "At", "Signature" }) t.Cell().BorderBottom(1).PaddingVertical(3).Text(head).SemiBold();
                    foreach (var signer in request.Signers.OrderBy(s => s.Order))
                    {
                        var signature = signed.FirstOrDefault(s => s.Id == signer.SignatureId);
                        foreach (var cell in new[] { signer.ActedBy ?? signer.Name, signer.RoleLabel ?? "Signer", signer.Meaning, Time(signature?.SignedAt ?? signer.ActedAt), signature?.Number ?? "" })
                        {
                            t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4).Text(cell);
                        }
                    }
                });
                c.Item().Text("History").FontSize(12).Bold();
                c.Item().Column(h =>
                {
                    foreach (var e in request.History) h.Item().Text($"{Time(e.At)}   {(e.Action == "SentBack" ? "Sent back" : e.Action)} by {e.By}{(e.Remark is null ? "" : $" – {e.Remark}")}");
                });
                c.Item().Text("These are electronic signatures sealed by Asset360 (HMAC-SHA256); each can be checked in the Signature Engine by its number. They are not certificate-based (PKI) signatures.")
                    .FontSize(8.5f).FontColor(Colors.Grey.Darken1);
            });
            p.Footer().AlignRight().Text(t => { t.Span("Signature record, page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages(); });
        })).GeneratePdf();
    }

    private static bool IsPdf(string name) => name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    private static string FileName(string name)
    {
        var plain = Regex.Replace(Regex.Replace(name, @"\.[A-Za-z0-9]{1,5}$", ""), @"[^\p{L}\p{N}._-]+", "_").Trim('_', '.');
        return plain.Length == 0 ? "document" : plain[..Math.Min(100, plain.Length)];
    }

    private static async Task<byte[]> BytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }
}
