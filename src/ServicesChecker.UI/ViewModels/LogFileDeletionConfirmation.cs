using System.Globalization;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

/// <summary>What the user confirms before log files are deleted from disk.</summary>
public sealed class LogFileDeletionConfirmation
{
    public LogFileDeletionConfirmation(IReadOnlyList<LogFileItemViewModel> files, bool deleteAll)
    {
        DeleteAll = deleteAll;
        FilePaths = [.. files.Select(f => f.FilePath)];
        Title = string.Format(CultureInfo.CurrentCulture, Strings.ConfigConfirmDeleteTitle, files.Count);
        Lines = [.. files.Select(f => f.IsFromProfile
            ? string.Format(CultureInfo.CurrentCulture, Strings.ConfigConfirmDeleteProfileLine, DisplayPath.Of(f.FilePath))
            : DisplayPath.Of(f.FilePath))];

        var fromProfile = files.Count(f => f.IsFromProfile);
        if (fromProfile > 0)
        {
            ProfileText = string.Format(CultureInfo.CurrentCulture, Strings.ConfigConfirmDeleteProfileCount, fromProfile);
        }
    }

    /// <summary>True for "Delete All From Disk", false for a single file.</summary>
    public bool DeleteAll { get; }

    public IReadOnlyList<string> FilePaths { get; }
    public string Title { get; }

    /// <summary>One line per file, as <see cref="DisplayPath.Of"/> shows it; a file listed by the team profile is marked.</summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>How many of the files the team profile lists; null when none.</summary>
    public string? ProfileText { get; }
}
