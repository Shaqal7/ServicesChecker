namespace ServicesChecker.Domain.Entities;

/// <summary>
/// Codes of steps, progress events, errors and warnings of a package fetch (spec 5.2).
/// Arguments are listed with each code; texts are produced by the presentation layer.
/// </summary>
public static class PackageFetchCodes
{
    /// <summary>Operation name in <see cref="OperationReport.Operation"/>.</summary>
    public const string Operation = "fetch";

    // Steps (also reported as progress when they start)

    /// <summary>
    /// The package is chosen in the source directory. Progress arguments: source directory. Recorded step
    /// arguments on success: chosen path (the inner file when there is one), displayed version (may be empty).
    /// </summary>
    public const string StepPick = "pick";

    /// <summary>The fetched package is the same as the saved one; nothing is copied. Arguments: displayed version.</summary>
    public const string StepUpToDate = "upToDate";

    /// <summary>The package is copied to the staging directory. Arguments: copied path.</summary>
    public const string StepCopy = "copy";

    /// <summary>The archive is extracted to the staging directory. Arguments: archive path.</summary>
    public const string StepExtract = "extract";

    /// <summary>The previous target is replaced with the new content. Arguments: target path.</summary>
    public const string StepReplace = "replace";

    /// <summary>The fetched identity is written to the deploy state. No arguments.</summary>
    public const string StepSaveState = "saveState";

    // Progress only

    /// <summary>A file was copied or extracted. Arguments: relative path, files done, files total.</summary>
    public const string ProgressFile = "file";

    // Errors

    /// <summary>The source is not in the merged configuration (missing or rejected). Arguments: source name.</summary>
    public const string SourceNotFound = "sourceNotFound";

    /// <summary>The working folder is not set or not absolute. No arguments.</summary>
    public const string PackagesRootNotSet = "packagesRootNotSet";

    /// <summary>The working folder does not exist and cannot be created. Arguments: path, reason.</summary>
    public const string PackagesRootUnavailable = "packagesRootUnavailable";

    /// <summary>The source directory cannot be read. Arguments: source directory, reason.</summary>
    public const string SourceUnavailable = "sourceUnavailable";

    /// <summary>No candidate matches the pattern. Arguments: directory, pattern.</summary>
    public const string NoMatchingItems = "noMatchingItems";

    /// <summary>The source entry cannot be fetched as configured (e.g. extract without a zip). Arguments: source name, reason.</summary>
    public const string InvalidSource = "invalidSource";

    /// <summary>The target does not lie strictly under the working folder (also through a junction or a symbolic link) or uses a reserved name. Arguments: target.</summary>
    public const string TargetOutsideRoot = "targetOutsideRoot";

    /// <summary>The archive cannot be read. Arguments: archive path, reason.</summary>
    public const string ArchiveInvalid = "archiveInvalid";

    /// <summary>An archive entry points outside the target directory; nothing was extracted. Arguments: archive path, entry.</summary>
    public const string ArchiveEntryOutsideTarget = "archiveEntryOutsideTarget";

    /// <summary>Copying or extracting failed. Arguments: reason.</summary>
    public const string CopyFailed = "copyFailed";

    /// <summary>The previous target could not be replaced; it is unchanged. Arguments: target path, reason.</summary>
    public const string ReplaceFailed = "replaceFailed";

    /// <summary>
    /// The replace failed and the previous target could not be moved back; it is kept in the staging
    /// directory and is moved back by the next fetch of the source. Arguments: target path, kept path, reason.
    /// </summary>
    public const string ReplaceRestoreFailed = "replaceRestoreFailed";

    /// <summary>The fetch was cancelled before the target was replaced. No arguments.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>An unexpected error ended the fetch; the previous target is unchanged. Arguments: reason.</summary>
    public const string UnexpectedError = "unexpectedError";

    // Warnings

    /// <summary>The staging directory could not be removed; the next fetch removes it. Arguments: path, reason.</summary>
    public const string StagingNotRemoved = "stagingNotRemoved";
}
