namespace nbrs.Drop.Core.Models;

/// <summary>
/// Mock page descriptor used for the UI prototype before integrating PDFium rendering.
/// </summary>
public sealed record MockPdfPageInfo(
    int PageNumber,
    string DefaultName,
    string HeaderLabel,
    string BodyPreviewTitle,
    string BodyPreviewSubtitle,
    string AccentHex);
