using System.Globalization;
using System.Text;

namespace Stagecraft.Timeline;

/// <summary>Builds take directory names: <c>&lt;yyyy-MM-dd_HH-mm-ss&gt;_&lt;script-slug&gt;[_&lt;label&gt;]</c> (spec 02 §6.1).</summary>
public static class TakeFolderNaming
{
    public static string FormatFolderName(DateTime timestamp, string scriptPath, string? label = null)
    {
        ArgumentNullException.ThrowIfNull(scriptPath);
        var timePart = timestamp.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        var baseName = Path.GetFileNameWithoutExtension(scriptPath);
        var scriptSlug = Slugify(baseName);
        if (string.IsNullOrEmpty(scriptSlug)) scriptSlug = "take";

        if (string.IsNullOrWhiteSpace(label)) return $"{timePart}_{scriptSlug}";
        var labelSlug = Slugify(label);
        return string.IsNullOrEmpty(labelSlug) ? $"{timePart}_{scriptSlug}" : $"{timePart}_{scriptSlug}_{labelSlug}";
    }

    public static string Slugify(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        var dashPending = false;
        foreach (var ch in text)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                if (dashPending && sb.Length > 0) sb.Append('-');
                sb.Append(char.ToLowerInvariant(ch));
                dashPending = false;
            }
            else
            {
                dashPending = true;
            }
        }
        return sb.ToString();
    }
}
