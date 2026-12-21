using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Persistence;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// Backups of one deployment in <c>packagesRoot\_backups\&lt;segment&gt;\&lt;yyyyMMdd-HHmmssfff&gt;</c> (UTC). The segment is
/// derived from the deployment name like a lock file name (readable part plus a hash), so a name such as <c>..</c> or
/// one with <c>\</c> never points at another directory. A backup holds the files the run overwrites or removes in
/// <c>files\</c> and <c>backup.json</c> with the lists of overwritten, added and removed files; the previous identity
/// and manifest are in the deploy state (<see cref="BackupRecord"/>).
/// </summary>
internal sealed partial class DeploymentBackups
{
    public const string BackupsDirectoryName = "_backups";
    private const string FilesDirectory = "files";
    private const string DescriptionFile = "backup.json";
    private const string NameFormat = "yyyyMMdd-HHmmssfff";

    private DeploymentBackups(string root) => Root = root;

    /// <summary>Directory with every backup of the deployment.</summary>
    public string Root { get; }

    /// <summary>
    /// Backups of <paramref name="deploymentName"/> under <paramref name="packagesRoot"/>; null when the directory would
    /// not lie strictly under <c>_backups</c> or an existing part of it is a junction or a symbolic link.
    /// </summary>
    public static DeploymentBackups? For(string packagesRoot, string deploymentName)
    {
        var lockName = FileOperationLock.FileNameFor(OperationScope.Deployment(deploymentName));
        var segment = Path.GetFileNameWithoutExtension(lockName);
        string backups;
        string root;
        try
        {
            backups = Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(packagesRoot)), BackupsDirectoryName);
            root = Path.GetFullPath(Path.Combine(backups, segment));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (!string.Equals(Path.GetDirectoryName(root), backups, StringComparison.OrdinalIgnoreCase))
            return null;
        if (IsLink(backups) || IsLink(root))
            return null;
        return new DeploymentBackups(root);
    }

    /// <summary>Checked again right before writing: no part of the backup directory became a junction or a symbolic link.</summary>
    public bool IsPlainDirectory() => !IsLink(Path.GetDirectoryName(Root)!) && !IsLink(Root);

    /// <summary>Path of a backup directory, for messages and for names this class generated.</summary>
    public string PathOf(string backupName) => Path.Combine(Root, backupName);

    /// <summary>
    /// Path of a backup named in the deploy state: null unless the name has the time-stamp format, so a hand-edited
    /// or damaged entry (<c>..\x</c>, a rooted path) never reads or restores files from outside <see cref="Root"/>.
    /// </summary>
    private string? Resolve(string backupName) =>
        BackupNamePattern().IsMatch(backupName) ? Path.Combine(Root, backupName) : null;

    /// <summary>A new time-stamped name not used on disk or in <paramref name="registered"/> (later by 1 ms when taken).</summary>
    public string NewName(DateTimeOffset now, IEnumerable<BackupRecord> registered)
    {
        var taken = registered.Select(b => b.Directory).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var time = now.ToUniversalTime();
        while (true)
        {
            var name = time.ToString(NameFormat, CultureInfo.InvariantCulture);
            if (!taken.Contains(name) && !Directory.Exists(PathOf(name)))
                return name;
            time = time.AddMilliseconds(1);
        }
    }

    /// <summary>
    /// Writes a complete backup: copies of <paramref name="overwritten"/> and <paramref name="removed"/> from the
    /// installation, then the description. A failure removes what was written and rethrows.
    /// </summary>
    public async Task<BackupContent> CreateAsync(
        string name, string installDir, IReadOnlyList<string> overwritten, IReadOnlyList<string> added, IReadOnlyList<string> removed)
    {
        var directory = PathOf(name);
        try
        {
            var files = Path.Combine(directory, FilesDirectory);
            Directory.CreateDirectory(files);
            foreach (var relative in overwritten.Concat(removed))
            {
                var target = Path.Combine(files, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(installDir, relative), target, overwrite: true);
            }

            var content = new BackupContent { Overwritten = [.. overwritten], Added = [.. added], Removed = [.. removed] };
            await AtomicFileWriter.WriteAllTextAsync(
                Path.Combine(directory, DescriptionFile), JsonSerializer.Serialize(content, OperationJson.Indented), CancellationToken.None);
            return content;
        }
        catch
        {
            TryDelete(directory, out _);
            throw;
        }
    }

    /// <summary>The description of a backup; null with the reason when it is missing or cannot be read.</summary>
    public BackupContent? Read(string name, out string? error)
    {
        error = null;
        if (Resolve(name) is not { } directory)
        {
            error = "not a backup directory name";
            return null;
        }

        var path = Path.Combine(directory, DescriptionFile);
        try
        {
            var content = JsonSerializer.Deserialize<BackupContent>(File.ReadAllText(path), OperationJson.Indented);
            if (content is null)
                error = "the backup description is empty";
            return content;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>Whether the backup holds a copy of <paramref name="relative"/>.</summary>
    public bool HasFile(string name, string relative) =>
        Resolve(name) is { } directory
        && DeploymentFiles.Under(Path.Combine(directory, FilesDirectory), relative) is { } path && File.Exists(path);

    /// <summary>
    /// Puts the installation back to what the backup describes: overwritten and removed files are copied back (a file
    /// missing from the backup is left as it is, one already equal is not written), added files are deleted. Returns
    /// the relative paths that could not be restored, each reported through <paramref name="restored"/> otherwise. A
    /// name that is not a backup directory name restores nothing and returns every listed path.
    /// </summary>
    public List<string> Restore(string name, BackupContent content, string installDir, Action<string>? restored = null)
    {
        if (Resolve(name) is not { } directory)
            return [.. content.Overwritten.Concat(content.Removed).Concat(content.Added).Distinct(StringComparer.OrdinalIgnoreCase)];

        var failures = new List<string>();
        var files = Path.Combine(directory, FilesDirectory);
        foreach (var relative in content.Overwritten.Concat(content.Removed).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var source = DeploymentFiles.Under(files, relative);
            var target = DeploymentFiles.Under(installDir, relative);
            if (source is null || target is null || !File.Exists(source))
                continue;
            if (File.Exists(target) && DeploymentFiles.SameContent(source, target))
                continue;
            try
            {
                DeploymentFiles.CopyOver(source, target);
                restored?.Invoke(relative);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add(relative);
            }
        }

        foreach (var relative in content.Added)
        {
            var target = DeploymentFiles.Under(installDir, relative);
            if (target is null || !File.Exists(target))
                continue;
            try
            {
                DeploymentFiles.Delete(target);
                restored?.Invoke(relative);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add(relative);
            }
        }

        return failures;
    }

    /// <summary>
    /// Removes a backup directory, but only one whose name has the time-stamp format and that lies directly in
    /// <see cref="Root"/>: retention never deletes anything else.
    /// </summary>
    public bool Remove(string name, out string? error)
    {
        error = null;
        if (Resolve(name) is not { } path)
        {
            error = "not a backup directory name";
            return false;
        }

        var directory = Path.GetFullPath(path);
        if (!string.Equals(Path.GetDirectoryName(directory), Root, StringComparison.OrdinalIgnoreCase))
        {
            error = "not a backup directory";
            return false;
        }

        return TryDelete(directory, out error);
    }

    private static bool TryDelete(string path, out string? error)
    {
        error = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (!Directory.Exists(path))
                    return true;
                if (attempt > 0)
                {
                    foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(path, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = ex.Message;
                Thread.Sleep(50 * (attempt + 1));
            }
        }

        return false;
    }

    private static bool IsLink(string path)
    {
        var directory = new DirectoryInfo(path);
        return directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0;
    }

    [GeneratedRegex(@"^\d{8}-\d{9}$", RegexOptions.CultureInvariant)]
    private static partial Regex BackupNamePattern();
}

/// <summary>Content of <c>backup.json</c>: relative paths of the files a run overwrote, added and removed.</summary>
internal sealed class BackupContent
{
    public List<string> Overwritten { get; set; } = [];
    public List<string> Added { get; set; } = [];
    public List<string> Removed { get; set; } = [];
}
