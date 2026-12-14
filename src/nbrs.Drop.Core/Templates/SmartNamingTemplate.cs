using System.Text.RegularExpressions;

namespace nbrs.Drop.Core.Templates;

/// <summary>
/// Formats output PDF filenames using smart placeholders such as [الاسم] and [الرقم].
/// </summary>
public static partial class SmartNamingTemplate
{
    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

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
    /// </summary>
    public static IReadOnlyList<string> ParseNameList(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return Array.Empty<string>();
        }

        var lines = rawText
            .Split(new[] { "\r\n", "\n", "\r", "\t" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();

        return lines;
    }

    private static string SanitizeFileName(string input)
    {
        var cleaned = new string(input.Where(ch => !InvalidFileNameChars.Contains(ch)).ToArray());
        cleaned = MultiSpaceRegex().Replace(cleaned, " ").Trim();
        return string.IsNullOrEmpty(cleaned) ? "ملف" : cleaned;
    }

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();
}
