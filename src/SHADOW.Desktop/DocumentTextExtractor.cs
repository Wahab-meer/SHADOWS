using DocumentFormat.OpenXml.Packaging;
using System.IO;
using UglyToad.PdfPig;

namespace SHADOW.Desktop;

internal sealed record DocumentExtractionResult(string Text, string Note);

/// <summary>
/// Bounded, read-only extraction for text-based PDF and DOCX documents.
/// Files are processed locally and their contents are never sent to a service.
/// </summary>
internal static class DocumentTextExtractor
{
    public const long MaximumFileBytes = 10 * 1024 * 1024;
    public const int MaximumPdfPages = 40;
    public const int MaximumCharacters = 500_000;

    public static DocumentExtractionResult Extract(string path, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("The document no longer exists.", path);
        if (info.Length > MaximumFileBytes)
            return new DocumentExtractionResult(string.Empty, "Document extraction is limited to files up to 10 MB.");

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".pdf" => ExtractPdf(path, cancellationToken),
            ".docx" => ExtractDocx(path, cancellationToken),
            _ => new DocumentExtractionResult(string.Empty, "This document format is not supported for text extraction.")
        };
    }

    private static DocumentExtractionResult ExtractPdf(string path, CancellationToken cancellationToken)
    {
        using var document = PdfDocument.Open(path);
        var text = new System.Text.StringBuilder();
        var pagesRead = 0;

        foreach (var page in document.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pagesRead >= MaximumPdfPages)
                break;

            if (text.Length > 0)
                text.AppendLine();
            text.Append(page.Text);
            pagesRead++;

            if (text.Length >= MaximumCharacters)
                break;
        }

        var truncated = document.NumberOfPages > pagesRead || text.Length > MaximumCharacters;
        if (text.Length > MaximumCharacters)
            text.Length = MaximumCharacters;

        var extracted = text.ToString();
        var note = string.IsNullOrWhiteSpace(extracted)
            ? "No selectable text was found. This may be a scanned PDF; OCR is not included."
            : truncated
                ? $"Preview/search text is limited to the first {pagesRead} pages or {MaximumCharacters:N0} characters."
                : $"Extracted text from {pagesRead} PDF page(s).";

        return new DocumentExtractionResult(extracted, note);
    }

    private static DocumentExtractionResult ExtractDocx(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var document = WordprocessingDocument.Open(path, false);
        var body = document.MainDocumentPart?.Document?.Body;
        var text = body?.InnerText ?? string.Empty;
        cancellationToken.ThrowIfCancellationRequested();

        var truncated = text.Length > MaximumCharacters;
        if (truncated)
            text = text[..MaximumCharacters];

        var note = string.IsNullOrWhiteSpace(text)
            ? "No readable text was found in this Word document."
            : truncated
                ? $"Extracted text is limited to {MaximumCharacters:N0} characters."
                : "Extracted text from the Word document.";

        return new DocumentExtractionResult(text, note);
    }
}
