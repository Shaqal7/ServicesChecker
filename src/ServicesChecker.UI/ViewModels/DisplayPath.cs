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

        return DisplayText.Escape(full);
    }
}
