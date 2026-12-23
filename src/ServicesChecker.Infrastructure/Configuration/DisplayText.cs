using System.Buffers;
using System.Globalization;
using System.Text;

namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>Configured text as it is shown to a person or an MCP client.</summary>
public static class DisplayText
{
    /// <summary>The configured name of a log file; the file name of its path when the entry has none.</summary>
    public static string LogFileName(string? fileName, string filePath) =>
        string.IsNullOrWhiteSpace(fileName) ? Path.GetFileName(filePath) : fileName;

    /// <summary>
    /// True when <paramref name="value"/> holds a character that is invisible or changes how the text around it is
    /// displayed: a control, formatting, line or paragraph separator code point (also outside the basic plane, such
    /// as the tag characters) or an unpaired surrogate.
    /// </summary>
    public static bool HasHiddenCharacters(string value)
    {
        for (var i = 0; i < value.Length;)
        {
            if (IsHidden(value, i, out _, out var length))
                return true;
            i += length;
        }

        return false;
    }

    /// <summary>
    /// <paramref name="value"/> with every hidden character (see <see cref="HasHiddenCharacters"/>) written as
    /// <c>[U+XXXX]</c>, so it stays on its line and reads in the order it is stored in.
    /// </summary>
    /// <param name="keepTabs">True for lines of file content and command output, where tabs carry the layout.</param>
    public static string Escape(string value, bool keepTabs = false)
    {
        var text = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length;)
        {
            if (IsHidden(value, i, out var codePoint, out var length) && !(keepTabs && codePoint == '\t'))
                text.Append(CultureInfo.InvariantCulture, $"[U+{codePoint:X4}]");
            else
                text.Append(value, i, length);
            i += length;
        }

        return text.ToString();
    }

    /// <summary>Reads the code point at <paramref name="index"/>; <paramref name="length"/> is its length in the string.</summary>
    private static bool IsHidden(string value, int index, out int codePoint, out int length)
    {
        if (Rune.DecodeFromUtf16(value.AsSpan(index), out var rune, out length) != OperationStatus.Done)
        {
            codePoint = value[index];
            length = 1;
            return true;
        }

        codePoint = rune.Value;
        return Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
    }
}
