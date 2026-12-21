using System.IO.Enumeration;
using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// Which files of a package a deployment copies and compares (spec 4.3, 5.3). Patterns use <c>*</c> and <c>?</c>,
/// ignore case and are relative to the package root: <c>excludeDirs</c> match a directory path
/// (<c>config</c>, <c>plugins\old*</c>; <c>*</c> = every subdirectory), <c>excludeFiles</c> and <c>compareFiles</c>
/// match the relative file path (<c>app.config</c> is the root file only, <c>*.config</c> any depth).
/// </summary>
internal static class DeploymentFiles
{
    private static readonly EnumerationOptions AllFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        MatchType = MatchType.Simple
    };

    /// <summary>
    /// Files of the package folder: to copy (after the exclusions and without compared files), to compare, and
    /// every file of the package before the exclusions (cleanup never removes those). Lists are sorted.
    /// </summary>
    public static DeploymentFileList List(string packageFolder, Deployment deployment)
    {
        var all = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(packageFolder, "*", AllFiles))
            all.Add(Path.GetRelativePath(packageFolder, file));

        var copy = new List<string>();
        var compare = new List<string>();
        foreach (var relative in all)
        {
            if (IsExcluded(relative, deployment))
                continue;
            if (MatchesAny(deployment.CompareFiles, relative))
                compare.Add(relative);
            else
                copy.Add(relative);
        }

        return new DeploymentFileList(copy, compare, new HashSet<string>(all, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Whether a relative path is skipped by <c>excludeDirs</c> or <c>excludeFiles</c> or only compared.</summary>
    public static bool IsExcludedOrCompared(string relative, Deployment deployment) =>
        IsExcluded(relative, deployment) || MatchesAny(deployment.CompareFiles, relative);

    private static bool IsExcluded(string relative, Deployment deployment)
    {
        if (MatchesAny(deployment.ExcludeFiles, relative))
            return true;

        var directory = Path.GetDirectoryName(relative);
        if (string.IsNullOrEmpty(directory) || deployment.ExcludeDirs.Count == 0)
            return false;

        // Every directory on the way: "a", "a\b", ... so "config" also excludes "config\sub".
        var segments = directory.Split(Path.DirectorySeparatorChar);
        for (var i = 1; i <= segments.Length; i++)
        {
            if (MatchesAny(deployment.ExcludeDirs, string.Join(Path.DirectorySeparatorChar, segments, 0, i)))
                return true;
        }

        return false;
    }

    private static bool MatchesAny(IEnumerable<string> patterns, string relative)
    {
        // The matcher treats '\' as an escape character: compare with '/' as the separator on both sides.
        var path = relative.Replace('\\', '/');
        foreach (var pattern in patterns)
        {
            var normalized = pattern.Trim().Replace('\\', '/').Trim('/');
            if (normalized.StartsWith("./", StringComparison.Ordinal))
                normalized = normalized[2..];
            if (normalized.Length > 0 && FileSystemName.MatchesSimpleExpression(normalized, path, ignoreCase: true))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Full path of <paramref name="relative"/> strictly under <paramref name="root"/>; null for a rooted path or one
    /// that leaves the root (entries of the state file or of a backup description may have been edited by hand).
    /// </summary>
    public static string? Under(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':'))
            return null;

        try
        {
            var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(fullRoot, relative));
            return full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) && full.Length > fullRoot.Length ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Copies a file over an existing one, also a read-only one, keeping the modification time.</summary>
    public static void CopyOver(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        ClearReadOnly(destination);
        File.Copy(source, destination, overwrite: true);
    }

    public static void Delete(string path)
    {
        ClearReadOnly(path);
        File.Delete(path);
    }

    /// <summary>
    /// Whether the file looks binary: a NUL byte in its first 8000 bytes (the heuristic of git). A file that cannot be
    /// read counts as not binary; reading it for the line difference reports the error.
    /// </summary>
    public static bool LooksBinary(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[8000];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return buffer.AsSpan(0, read).Contains((byte)0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Byte comparison; a file that cannot be read counts as different.</summary>
    public static bool SameContent(string first, string second)
    {
        try
        {
            using var a = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var b = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (a.Length != b.Length)
                return false;

            var bufferA = new byte[81920];
            var bufferB = new byte[81920];
            while (true)
            {
                var read = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
                if (read == 0)
                    return true;
                if (b.ReadAtLeast(bufferB, read, throwOnEndOfStream: false) != read)
                    return false;
                if (!bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read)))
                    return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void ClearReadOnly(string path)
    {
        if (!File.Exists(path))
            return;
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
    }
}

/// <summary>Relative paths of a package: to copy, to compare, and all of them before the exclusions.</summary>
internal sealed record DeploymentFileList(
    IReadOnlyList<string> Copy,
    IReadOnlyList<string> Compare,
    IReadOnlySet<string> All);
