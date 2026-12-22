using System.Globalization;
using System.Text;

namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>Configured text as it is shown to a person or an MCP client.</summary>
public static class DisplayText
{
    /// <summary>
    /// <paramref name="value"/> with control and formatting characters (for example line breaks and bidirectional
    /// overrides) written as <c>[U+XXXX]</c>, so it stays on its line and reads in the order it is stored in.
    /// </summary>
    public static string Escape(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (ConfigurationValidator.IsControlOrFormat(c))
                text.Append(CultureInfo.InvariantCulture, $"[U+{(int)c:X4}]");
            else
                text.Append(c);
        }

        return text.ToString();
    }
}
