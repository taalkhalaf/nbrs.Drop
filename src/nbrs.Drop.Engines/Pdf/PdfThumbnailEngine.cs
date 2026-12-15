using System.Runtime.InteropServices;
using PDFiumCore;
using SkiaSharp;

namespace nbrs.Drop.Engines.Pdf;

/// <summary>
/// Renders PDF page thumbnails locally using PDFium without loading the entire document into managed memory.
/// </summary>
public sealed class PdfThumbnailEngine : IDisposable
{
    private static readonly object LibraryLock = new();
    private static bool _libraryInitialized;

    private FpdfDocumentT? _document;
    private bool _disposed;

    public int PageCount { get; private set; }

    public static void EnsureLibraryInitialized()
    {
        lock (LibraryLock)
        {
            if (!_libraryInitialized)
            {
                fpdfview.FPDF_InitLibrary();
                _libraryInitialized = true;
            }
        }
    }

    public static void DestroyLibrary()
    {
        lock (LibraryLock)
        {
            if (_libraryInitialized)
            {
                fpdfview.FPDF_DestroyLibrary();
                _libraryInitialized = false;
            }
        }
    }

    public int OpenDocument(string filePath)
    {
        CloseDocument();
        EnsureLibraryInitialized();

        _document = fpdfview.FPDF_LoadDocument(filePath, null);
        if (_document is null || _document.__Instance == nint.Zero)
        {
            throw new InvalidOperationException("تعذر فتح ملف الـ PDF. تأكد من أن الملف صالح وغير محمي بكلمة مرور.");
        }

        PageCount = fpdfview.FPDF_GetPageCount(_document);
        return PageCount;
    }

    public byte[] RenderPageThumbnailJpeg(int pageIndex, int maxWidth = 340, int quality = 85)
    {
        var bmpBytes = RenderPageThumbnailBmp(pageIndex, maxWidth);
        using var bitmap = SKBitmap.Decode(bmpBytes)
            ?? throw new InvalidOperationException($"تعذر ترميز الصفحة {pageIndex + 1}.");
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }

    public byte[] RenderPageThumbnailBmp(int pageIndex, int maxWidth = 340)
    {
        if (_document is null)
        {
            throw new InvalidOperationException("لم يتم فتح أي مستند PDF.");
        }

        if (pageIndex < 0 || pageIndex >= PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        }

        var page = fpdfview.FPDF_LoadPage(_document, pageIndex);
        if (page is null || page.__Instance == nint.Zero)
        {
            throw new InvalidOperationException($"تعذر تحميل الصفحة رقم {pageIndex + 1}.");
        }

        try
        {
            var pageWidth = fpdfview.FPDF_GetPageWidthF(page);
            var pageHeight = fpdfview.FPDF_GetPageHeightF(page);
            if (pageWidth <= 0 || pageHeight <= 0)
            {
                pageWidth = 595;
                pageHeight = 842;
            }

            var scale = maxWidth / pageWidth;
            var width = Math.Max(1, (int)Math.Round(pageWidth * scale));
            var height = Math.Max(1, (int)Math.Round(pageHeight * scale));

            var bitmap = fpdfview.FPDFBitmapCreate(width, height, 0);
            if (bitmap is null || bitmap.__Instance == nint.Zero)
            {
                throw new InvalidOperationException("تعذر إنشاء صورة المصغرة.");
            }

            try
            {
                // Fill with opaque white paper background
                fpdfview.FPDFBitmapFillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
                fpdfview.FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, 0);

                var bufferPtr = fpdfview.FPDFBitmapGetBuffer(bitmap);
                var stride = fpdfview.FPDFBitmapGetStride(bitmap);

                return BuildBmpBytes(bufferPtr, width, height, stride);
            }
            finally
            {
                fpdfview.FPDFBitmapDestroy(bitmap);
            }
        }
        finally
        {
            fpdfview.FPDF_ClosePage(page);
        }
    }

    private static byte[] BuildBmpBytes(nint bufferPtr, int width, int height, int stride)
    {
        const int headerSize = 54;
        var rowBytes = width * 4;
        var imageSize = rowBytes * height;
        var bmp = new byte[headerSize + imageSize];

        // BITMAPFILEHEADER (14 bytes)
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.TryWriteBytes(bmp.AsSpan(2, 4), headerSize + imageSize);
        BitConverter.TryWriteBytes(bmp.AsSpan(10, 4), headerSize);

        // BITMAPINFOHEADER (40 bytes) — negative height indicates top-down BGRA
        BitConverter.TryWriteBytes(bmp.AsSpan(14, 4), 40);
        BitConverter.TryWriteBytes(bmp.AsSpan(18, 4), width);
        BitConverter.TryWriteBytes(bmp.AsSpan(22, 4), -height);
        BitConverter.TryWriteBytes(bmp.AsSpan(26, 2), (short)1);
        BitConverter.TryWriteBytes(bmp.AsSpan(28, 2), (short)32);
        BitConverter.TryWriteBytes(bmp.AsSpan(34, 4), imageSize);

        for (var y = 0; y < height; y++)
        {
            var srcRow = bufferPtr + (y * stride);
            var dstOffset = headerSize + (y * rowBytes);
            Marshal.Copy(srcRow, bmp, dstOffset, rowBytes);
        }

        return bmp;
    }

    public void CloseDocument()
    {
        if (_document is not null)
        {
            fpdfview.FPDF_CloseDocument(_document);
            _document = null;
            PageCount = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        CloseDocument();
        _disposed = true;
    }
}
