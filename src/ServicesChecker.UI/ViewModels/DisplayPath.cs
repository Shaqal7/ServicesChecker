using System.Globalization;
using System.Text;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.UI.ViewModels;

/// <summary>A file path as it is shown before the file is changed on disk.</summary>
internal static class DisplayPath
{
    /// <summary>
    /// The full path Windows resolves <paramref name="path"/> to ("." and ".." segments removed), with control and
    /// formatting characters (for example bidirectional overrides) written as <c>[U+XXXX]</c>, so the line shows the
    /// file that will be affected; the path as given when it cannot be resolved.
    /// </summary>
    public static string Of(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            full = path;
        }

        var text = new StringBuilder(full.Length);
        foreach (var c in full)
        {
            if (ConfigurationValidator.IsControlOrFormat(c))
                text.Append(CultureInfo.InvariantCulture, $"[U+{(int)c:X4}]");
            else
                text.Append(c);
        }

        return text.ToString();
    }
}
