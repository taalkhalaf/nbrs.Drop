using System.Text.RegularExpressions;

namespace nbrs.Drop.Core.Templates;

/// <summary>
/// Formats output PDF filenames using smart placeholders such as [الاسم] and [الرقم].
/// </summary>
public static partial class SmartNamingTemplate
{
    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>
    /// Applies the naming template to a page name and index, returning a sanitized filename (without .pdf).
    /// </summary>
    public static string Format(string? template, string? pageName, int pageNumber)
    {
        var baseName = string.IsNullOrWhiteSpace(pageName)
            ? $"صفحة_{pageNumber:D2}"
            : pageName.Trim();

        string result;
        if (string.IsNullOrWhiteSpace(template))
        {
            result = baseName;
        }
        else
        {
            result = template.Trim();
            if (result.Contains("[الاسم]", StringComparison.Ordinal))
            {
                result = result.Replace("[الاسم]", baseName, StringComparison.Ordinal);
            }
            else
            {
                result = $"{result} - {baseName}";
            }

            result = result.Replace("[الرقم]", pageNumber.ToString("D2"), StringComparison.Ordinal);
        }

        return SanitizeFileName(result);
    }

    /// <summary>
    /// Splits pasted multi-line text (e.g., from Excel or Notepad) into clean, non-empty page names.
    /// Tabs inside a single Excel row are joined with a space instead of splitting into separate pages.
    /// </summary>
    public static IReadOnlyList<string> ParseNameList(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return Array.Empty<string>();
        }

        return rawText
            .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => MultiSpaceRegex().Replace(line.Replace('\t', ' '), " ").Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();
    }

    private static string SanitizeFileName(string input)
    {
        var cleaned = new string(input.Where(ch => !InvalidFileNameChars.Contains(ch)).ToArray());
        cleaned = MultiSpaceRegex().Replace(cleaned, " ").Trim().TrimEnd('.');
        if (string.IsNullOrEmpty(cleaned) || ReservedDeviceNames.Contains(cleaned))
        {
            return string.IsNullOrEmpty(cleaned) ? "ملف" : $"_{cleaned}";
        }

        return cleaned;
    }

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();
}
