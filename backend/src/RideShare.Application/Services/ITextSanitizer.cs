using System.Text;

namespace RideShare.Application.Services;

public interface ITextSanitizer
{
    /// <summary>
    /// Normalizes line endings to '\n', strips control characters other than '\n', and trims surrounding whitespace.
    /// Returns null when the resulting text is empty or whitespace-only.
    /// </summary>
    string? SanitizeOrNull(string? raw);

    /// <summary>
    /// Normalizes line endings to '\n', strips control characters other than '\n', and trims surrounding whitespace.
    /// Returns string.Empty when the resulting text is empty or whitespace-only.
    /// </summary>
    string SanitizeOrEmpty(string? raw);
}

public sealed class TextSanitizer : ITextSanitizer
{
    public static TextSanitizer Default { get; } = new();

    public string? SanitizeOrNull(string? raw)
    {
        var sanitized = SanitizeOrEmpty(raw);
        return sanitized.Length == 0 ? null : sanitized;
    }

    public string SanitizeOrEmpty(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (ch == '\n' || !char.IsControl(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
    }
}