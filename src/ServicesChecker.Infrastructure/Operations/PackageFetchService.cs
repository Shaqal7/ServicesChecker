using System.Diagnostics;
using System.IO.Compression;
using System.IO.Enumeration;
using System.Text.RegularExpressions;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// Fetches package sources into <c>packagesRoot\&lt;target&gt;</c> (spec 5.2).
/// <para>
/// Each run works in <c>packagesRoot\_staging\&lt;source stem&gt;\&lt;run&gt;</c>, where the source stem is the
/// name of the source's lock file. The new content is prepared in <c>content</c>; the replace renames the
/// old target to <c>previous</c>, renames <c>content</c> to the target and moves the old target back if
/// that fails, so the target is never left empty. A crash between the two renames leaves the old target in
/// <c>previous</c>; the next fetch of the source moves it back before doing anything else.
/// </para>
/// <para>
/// The state of the source stops describing the target before the replace and is saved with a new fetch id after
/// it (put back when the replace fails), so it never names a package the target does not hold.
/// </para>
/// <para>
/// All file work runs on a thread-pool thread (shares can block for a long time). Nothing is written to
/// standard output.
/// </para>
/// </summary>
public sealed partial class PackageFetchService : IPackageFetchService
{
    private const string StagingDirectory = "_staging";
    private const string ContentDirectory = "content";
    private const string PreviousDirectory = "previous";
    private const int CopyBufferSize = 81920;

    private readonly IMergedConfigurationService _configuration;
    private readonly IOperationLock _operationLock;
    private readonly IDeployStateStore _stateStore;
    private readonly IOperationLog _operationLog;
    private readonly IFileSystemService _fileSystem;
    private readonly TimeProvider _timeProvider;

    public PackageFetchService(
        IMergedConfigurationService configuration,
        IOperationLock operationLock,
        IDeployStateStore stateStore,
        IOperationLog operationLog,
        IFileSystemService fileSystem,
        TimeProvider timeProvider)
    {
        _configuration = configuration;
        _operationLock = operationLock;
        _stateStore = stateStore;
        _operationLog = operationLog;
        _fileSystem = fileSystem;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Name of the staging directory of a source in <c>packagesRoot\_staging</c>: the name of the source's
    /// lock file without its extension, so a leftover directory can be matched to its lock.
    /// </summary>
    public static string StagingDirectoryName(string sourceName) =>
        Path.GetFileNameWithoutExtension(FileOperationLock.FileNameFor(OperationScope.Source(sourceName)));

    public Task<PackageFetchResult> FetchAsync(
        string sourceName,
        bool force = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceName);
        return Task.Run(() => RunAsync(sourceName, heldLock: null, force, progress, log: true, cancellationToken));
    }

    public Task<PackageFetchResult> FetchUnderLockAsync(
        string sourceName,
        IOperationLockHandle heldLock,
        bool force = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceName);
        ArgumentNullException.ThrowIfNull(heldLock);
        if (!heldLock.Holds(OperationScope.Source(sourceName)))
            throw new ArgumentException($"The lock handle does not hold source:{sourceName}.", nameof(heldLock));

        return Task.Run(() => RunAsync(sourceName, heldLock, force, progress, log: false, cancellationToken));
    }

    public Task<IReadOnlyList<PackageFetchResult>> FetchAllAsync(
        bool force = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            var results = new List<PackageFetchResult>();
            MergedConfiguration configuration;
            try
            {
                configuration = await _configuration.GetAsync(cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return (IReadOnlyList<PackageFetchResult>)results;
            }

            foreach (var source in configuration.PackageSources)
            {
                if (cancellationToken.IsCancellationRequested)
                    break;
                results.Add(await RunAsync(source.Item.Name, heldLock: null, force, progress, log: true, cancellationToken));
            }

            return results;
        });

    public async Task<FetchedPackageInfo?> GetFetchedAsync(string sourceName, CancellationToken cancellationToken = default)
    {
        var configuration = await _configuration.GetAsync(cancellationToken: cancellationToken);
        var source = Find(configuration, sourceName);
        if (source is null)
            return null;

        var state = (await _stateStore.ReadAsync(cancellationToken)).State;
        state.Sources.TryGetValue(source.Name, out var fetched);
        var folder = configuration.PackagesRoot is null ? null : ResolveTarget(configuration.PackagesRoot, source.Target);
        return new FetchedPackageInfo(
            source.Name, fetched?.Identity, fetched?.Version, fetched?.FetchedAt, folder, folder is not null && Directory.Exists(folder));
    }

    /// <summary>
    /// Full path of <paramref name="target"/> when it lies strictly under <paramref name="packagesRoot"/>, also
    /// physically (no existing folder between them is a junction or a symbolic link), and its first segment is not
    /// reserved (<c>_staging</c>, <c>_backups</c>, anything starting with <c>_</c>); otherwise null.
    /// </summary>
    internal static string? ResolveTarget(string packagesRoot, string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || Path.IsPathRooted(target))
            return null;

        string root;
        string full;
        try
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(packagesRoot));
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, target)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || full.Length == prefix.Length)
            return null;

        var segments = full[prefix.Length..].Split(Path.DirectorySeparatorChar);
        if (segments[0].StartsWith('_'))
            return null;

        return PassesThroughLink(root, segments) ? null : full;
    }

    /// <summary>
    /// True when an existing folder between <paramref name="root"/> and the target (the target itself excluded) is a
    /// reparse point (junction, symbolic link, mount point): writing the target would land outside the working folder.
    /// Missing folders are created by the replace as ordinary ones. The target itself may be a link: the replace
    /// moves the link away and removes it without writing through it.
    /// </summary>
    private static bool PassesThroughLink(string root, string[] segments)
    {
        var current = root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            current = Path.Combine(current, segments[i]);
            var folder = new DirectoryInfo(current);
            if (!folder.Exists)
                return false;
            if ((folder.Attributes & FileAttributes.ReparsePoint) != 0)
                return true;
        }

        return false;
    }

    private async Task<PackageFetchResult> RunAsync(
        string sourceName,
        IOperationLockHandle? heldLock,
        bool force,
        IProgress<OperationProgress>? progress,
        bool log,
        CancellationToken cancellationToken)
    {
        var run = new FetchRun(sourceName, progress, _timeProvider);
        try
        {
            await FetchCoreAsync(run, sourceName, heldLock, force, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            run.Fail(PackageFetchCodes.Cancelled);
        }
        catch (Exception ex)
        {
            run.Fail(PackageFetchCodes.UnexpectedError, ex.Message);
        }

        run.Report.FinishedAt = _timeProvider.GetLocalNow();
        if (log)
            await _operationLog.AppendAsync(run.Report);
        return new PackageFetchResult(run.Report, run.Identity, run.Version, run.TargetPath);
    }

    private async Task FetchCoreAsync(
        FetchRun run, string sourceName, IOperationLockHandle? heldLock, bool force, CancellationToken cancellationToken)
    {
        var configuration = await _configuration.GetAsync(cancellationToken: cancellationToken);
        var source = Find(configuration, sourceName);
        if (source is null)
        {
            run.Fail(PackageFetchCodes.SourceNotFound, sourceName);
            return;
        }

        run.SetTarget(source.Name);
        if (configuration.PackagesRoot is not { } root)
        {
            run.Fail(PackageFetchCodes.PackagesRootNotSet);
            return;
        }

        // Second line of defence behind the configuration validator: nothing outside the working folder.
        var targetPath = ResolveTarget(root, source.Target);
        if (targetPath is null)
        {
            run.Fail(PackageFetchCodes.TargetOutsideRoot, source.Target);
            return;
        }

        run.TargetPath = targetPath;
        if (InvalidCombination(source) is { } invalid)
        {
            run.Fail(PackageFetchCodes.InvalidSource, source.Name, invalid);
            return;
        }

        IOperationLockHandle? ownLock = null;
        if (heldLock is null)
        {
            var acquired = _operationLock.TryAcquire(OperationScope.Source(source.Name));
            if (!acquired.Acquired)
            {
                run.Fail(acquired.Error!);
                return;
            }

            ownLock = acquired.Handle;
        }

        try
        {
            await FetchLockedAsync(run, source, configuration, root, targetPath, force, cancellationToken);
        }
        finally
        {
            ownLock?.Dispose();
        }
    }

    private async Task FetchLockedAsync(
        FetchRun run, PackageSource source, MergedConfiguration configuration, string root, string targetPath,
        bool force, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            run.Fail(PackageFetchCodes.PackagesRootUnavailable, root, ex.Message);
            return;
        }

        var stagingRoot = Path.Combine(root, StagingDirectory);
        var ownStaging = Path.Combine(stagingRoot, StagingDirectoryName(source.Name));
        RecoverOwnStaging(run, ownStaging, targetPath);
        RemoveAbandonedStaging(stagingRoot, ownStaging, configuration);

        var picked = Pick(run, source);
        if (picked is null)
            return;

        run.Identity = picked.Identity;
        run.Version = picked.Version;

        var read = await _stateStore.ReadAsync(cancellationToken);
        run.AddWarnings(read.Warnings);
        read.State.Sources.TryGetValue(source.Name, out var last);
        // Without a fetch id the state does not describe the folder (saved before fetch ids existed, or by a fetch
        // that replaced the folder and could not save its state).
        if (!force
            && picked.Identity is not null
            && last?.FetchId is not null
            && string.Equals(last.Identity, picked.Identity, StringComparison.Ordinal)
            && Directory.Exists(targetPath))
        {
            run.Begin(PackageFetchCodes.StepUpToDate, picked.Version ?? string.Empty);
            run.Finish(StepResult.Skipped);
            run.Report.Status = OperationStatus.NoChange;
            return;
        }

        var runDirectory = Path.Combine(ownStaging, Guid.NewGuid().ToString("N"));
        var keepStaging = false;
        try
        {
            var content = Path.Combine(runDirectory, ContentDirectory);
            Directory.CreateDirectory(content);
            if (!await PrepareAsync(run, source, picked, content, cancellationToken))
                return;

            // The last point where cancellation is honoured: from here on the operation finishes consistently.
            cancellationToken.ThrowIfCancellationRequested();
            run.Begin(PackageFetchCodes.StepReplace, targetPath);
            var (forgotten, previous) = await ForgetFetchedAsync(run, source);
            if (!forgotten)
                return;

            keepStaging = !Replace(run, root, source, content, Path.Combine(runDirectory, PreviousDirectory));
            if (run.Report.Status == OperationStatus.Failed)
            {
                // The previous package is back in place (or the target was never touched): so is its state.
                if (!keepStaging)
                    await RestoreFetchedAsync(run, source, previous);
                return;
            }

            await SaveStateAsync(run, source, picked);
        }
        finally
        {
            if (!keepStaging)
                RemoveStaging(run, ownStaging);
        }
    }

    private static PackageSource? Find(MergedConfiguration configuration, string name) =>
        configuration.PackageSources
            .Select(s => s.Item)
            .FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    private static string? InvalidCombination(PackageSource source)
    {
        if (!string.IsNullOrWhiteSpace(source.Inner) && source.Pick != PackagePick.NewestFolder)
            return "inner can only be used with pick 'newestFolder'";
        if (source.Action == PackageAction.Extract && source.Pick == PackagePick.WholeFolder)
            return "action 'extract' needs a zip file, not a whole folder";
        if (source.Action == PackageAction.Extract && source.Pick == PackagePick.NewestFolder && string.IsNullOrWhiteSpace(source.Inner))
            return "action 'extract' of a folder needs an inner zip pattern";
        return null;
    }

    // ---- pick and identity --------------------------------------------------------------------

    private sealed record PickedPackage(FileSystemInfo Item, FileInfo? Inner, string? Identity, string? Version);

    private static PickedPackage? Pick(FetchRun run, PackageSource source)
    {
        run.Begin(PackageFetchCodes.StepPick, source.Source);
        try
        {
            var directory = new DirectoryInfo(source.Source);
            if (!directory.Exists)
            {
                run.Fail(PackageFetchCodes.SourceUnavailable, source.Source, "the directory does not exist or cannot be reached");
                return null;
            }

            PickedPackage picked;
            switch (source.Pick)
            {
                case PackagePick.WholeFolder:
                    picked = new PickedPackage(directory, null, null, null);
                    break;

                case PackagePick.NewestFile:
                {
                    var file = Newest(directory.EnumerateFiles(), source.EffectivePattern, source.EffectiveOrderBy);
                    if (file is null)
                    {
                        run.Fail(PackageFetchCodes.NoMatchingItems, source.Source, source.EffectivePattern);
                        return null;
                    }

                    picked = new PickedPackage(file, null, FileIdentity(file), Path.GetFileNameWithoutExtension(file.Name));
                    break;
                }

                default:
                {
                    var folder = Newest(directory.EnumerateDirectories(), source.EffectivePattern, source.EffectiveOrderBy);
                    if (folder is null)
                    {
                        run.Fail(PackageFetchCodes.NoMatchingItems, source.Source, source.EffectivePattern);
                        return null;
                    }

                    if (string.IsNullOrWhiteSpace(source.Inner))
                    {
                        picked = new PickedPackage(folder, null, FolderIdentity(folder), folder.Name);
                        break;
                    }

                    var inner = Newest(folder.EnumerateFiles(), source.Inner, PackageOrderBy.Modified);
                    if (inner is null)
                    {
                        run.Fail(PackageFetchCodes.NoMatchingItems, folder.FullName, source.Inner);
                        return null;
                    }

                    picked = new PickedPackage(folder, inner, FolderIdentity(folder, inner), folder.Name);
                    break;
                }
            }

            run.Finish(StepResult.Success, (picked.Inner ?? picked.Item).FullName, picked.Version ?? string.Empty);
            return picked;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            run.Fail(PackageFetchCodes.SourceUnavailable, source.Source, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// The newest visible candidate whose name matches <paramref name="pattern"/> (<c>*</c> and <c>?</c>, no case).
    /// Ties on the sort key go to the name that sorts last.
    /// </summary>
    private static T? Newest<T>(IEnumerable<T> entries, string pattern, PackageOrderBy orderBy) where T : FileSystemInfo
    {
        var candidates = entries
            .Where(e => (e.Attributes & FileAttributes.Hidden) == 0)
            .Where(e => FileSystemName.MatchesSimpleExpression(pattern, e.Name, ignoreCase: true));

        var ordered = orderBy switch
        {
            PackageOrderBy.Name => candidates
                .OrderByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(e => e.Name, StringComparer.Ordinal),
            PackageOrderBy.Modified => candidates
                .OrderByDescending(e => e.LastWriteTimeUtc)
                .ThenByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase),
            _ => candidates
                .OrderByDescending(e => e.CreationTimeUtc)
                .ThenByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase)
        };
        return ordered.FirstOrDefault();
    }

    private static string FileIdentity(FileInfo file) =>
        $"file|{file.Name}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";

    /// <summary>
    /// Folder name and creation time plus the inner file (name, size) or, without one, the number and total
    /// size of all files: a folder still being filled by a build gets a new identity and is fetched again.
    /// </summary>
    private static string FolderIdentity(DirectoryInfo folder, FileInfo? inner = null)
    {
        var head = $"folder|{folder.Name}|{folder.CreationTimeUtc.Ticks}";
        if (inner is not null)
            return $"{head}|inner|{inner.Name}|{inner.Length}";

        long count = 0;
        long size = 0;
        foreach (var file in folder.EnumerateFiles("*", DirectoryTree.AllFiles))
        {
            count++;
            size += file.Length;
        }

        return $"{head}|files|{count}|{size}";
    }

    // ---- copy and extract -----------------------------------------------------------------------

    private static async Task<bool> PrepareAsync(
        FetchRun run, PackageSource source, PickedPackage picked, string content, CancellationToken cancellationToken)
    {
        var item = picked.Inner ?? picked.Item;
        if (source.Action == PackageAction.Extract)
        {
            run.Begin(PackageFetchCodes.StepExtract, item.FullName);
            return await ExtractAsync(run, item.FullName, content, cancellationToken);
        }

        run.Begin(PackageFetchCodes.StepCopy, item.FullName);
        try
        {
            if (item is DirectoryInfo folder)
                await CopyFolderAsync(run, folder, content, cancellationToken);
            else
            {
                await CopyFileAsync(item.FullName, Path.Combine(content, item.Name), cancellationToken);
                run.Progress(PackageFetchCodes.ProgressFile, item.Name, "1", "1");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Fail(PackageFetchCodes.CopyFailed, ex.Message);
            return false;
        }

        run.Finish(StepResult.Success);
        return true;
    }

    private static async Task CopyFolderAsync(FetchRun run, DirectoryInfo folder, string content, CancellationToken cancellationToken)
    {
        foreach (var directory in folder.EnumerateDirectories("*", DirectoryTree.AllFiles))
            Directory.CreateDirectory(Path.Combine(content, Path.GetRelativePath(folder.FullName, directory.FullName)));

        var files = folder.EnumerateFiles("*", DirectoryTree.AllFiles).ToList();
        var total = files.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (var i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(folder.FullName, files[i].FullName);
            await CopyFileAsync(files[i].FullName, Path.Combine(content, relative), cancellationToken);
            run.Progress(PackageFetchCodes.ProgressFile, relative, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), total);
        }
    }

    private static async Task CopyFileAsync(string source, string destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
        await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize, FileOptions.Asynchronous))
        {
            await input.CopyToAsync(output, CopyBufferSize, cancellationToken);
        }

        File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(source));
    }

    /// <summary>
    /// Extracts a zip archive. Every entry is checked before anything is written: one entry that resolves
    /// outside <paramref name="content"/> (<c>..</c>, a rooted path, a stream name) rejects the whole archive.
    /// </summary>
    private static async Task<bool> ExtractAsync(FetchRun run, string archivePath, string content, CancellationToken cancellationToken)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(content)) + Path.DirectorySeparatorChar;
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var entries = new List<(ZipArchiveEntry Entry, string Path, bool IsDirectory)>(archive.Entries.Count);
            foreach (var entry in archive.Entries)
            {
                var path = EntryPath(root, entry.FullName);
                if (path is null)
                {
                    run.Fail(PackageFetchCodes.ArchiveEntryOutsideTarget, archivePath, entry.FullName);
                    return false;
                }

                var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')
                    || string.Equals(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase);
                entries.Add((entry, path, isDirectory));
            }

            var files = entries.Count(e => !e.IsDirectory).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var done = 0;
            foreach (var (entry, path, isDirectory) in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (isDirectory)
                {
                    Directory.CreateDirectory(path);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await using (var input = entry.Open())
                await using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferSize, FileOptions.Asynchronous))
                {
                    await input.CopyToAsync(output, CopyBufferSize, cancellationToken);
                }

                TrySetLastWriteTime(path, entry.LastWriteTime);
                done++;
                run.Progress(PackageFetchCodes.ProgressFile, entry.FullName, done.ToString(System.Globalization.CultureInfo.InvariantCulture), files);
            }
        }
        catch (InvalidDataException ex)
        {
            run.Fail(PackageFetchCodes.ArchiveInvalid, archivePath, ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Fail(PackageFetchCodes.CopyFailed, ex.Message);
            return false;
        }

        run.Finish(StepResult.Success);
        return true;
    }

    /// <summary>Full path of an archive entry under <paramref name="root"/> (ending with a separator); null when unsafe.</summary>
    private static string? EntryPath(string root, string entryName)
    {
        if (string.IsNullOrEmpty(entryName) || entryName.Contains(':') || entryName.Contains('\0'))
            return null;

        var relative = entryName.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(relative))
            return null;

        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(root, relative));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || full + Path.DirectorySeparatorChar == root
            ? full
            : null;
    }

    private static void TrySetLastWriteTime(string path, DateTimeOffset time)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, time.UtcDateTime);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // An archive with an unrepresentable time keeps the extraction time.
        }
    }

    // ---- replace, state, staging ----------------------------------------------------------------

    /// <summary>
    /// Replaces the target with <paramref name="content"/>. Returns false only when the old target could not be
    /// moved back after a failed replace: it is then kept in <paramref name="previous"/> and the staging
    /// directory must not be removed.
    /// </summary>
    private static bool Replace(FetchRun run, string root, PackageSource source, string content, string previous)
    {
        var target = ResolveTarget(root, source.Target);
        if (target is null || !string.Equals(target, run.TargetPath, StringComparison.OrdinalIgnoreCase))
        {
            run.Fail(PackageFetchCodes.TargetOutsideRoot, source.Target);
            return true;
        }

        var movedOld = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (File.Exists(target))
                throw new IOException("a file has the name of the target folder");
            if (Directory.Exists(target))
            {
                Directory.Move(target, previous);
                movedOld = true;
            }

            Directory.Move(content, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (movedOld && !Directory.Exists(target))
            {
                try
                {
                    Directory.Move(previous, target);
                }
                catch (Exception restore) when (restore is IOException or UnauthorizedAccessException)
                {
                    run.Fail(PackageFetchCodes.ReplaceRestoreFailed, target, previous, restore.Message);
                    return false;
                }
            }

            run.Fail(PackageFetchCodes.ReplaceFailed, target, ex.Message);
            return true;
        }

        run.Finish(StepResult.Success);
        return true;
    }

    /// <summary>
    /// Before the replace: the state of the source stops describing the folder (no identity, no fetch id), so a
    /// deploy confirmed for the previous package cannot pass if the replace succeeds and the state of the new
    /// package is not saved. When this cannot be saved, the fetch fails with nothing changed. Returns the entry it
    /// replaced, taken in the same write (not from an earlier read, which may have found the state unreadable).
    /// </summary>
    private async Task<(bool Saved, SourceState? Previous)> ForgetFetchedAsync(FetchRun run, PackageSource source)
    {
        SourceState? previous = null;
        var update = await _stateStore.UpdateAsync(state =>
        {
            state.Sources.TryGetValue(source.Name, out previous);
            state.Sources[source.Name] = new SourceState { Version = previous?.Version, FetchedAt = previous?.FetchedAt };
            return state;
        }, CancellationToken.None);

        run.AddWarnings(update.Warnings);
        if (update.Saved)
            return (true, previous);

        run.Fail(update.Error ?? new OperationMessage(OperationCodes.StateNotSaved, "unknown reason"));
        return (false, null);
    }

    /// <summary>
    /// After a failed replace that left the previous package in place: the entry taken by
    /// <see cref="ForgetFetchedAsync"/> describes the folder again (none: the entry is removed, and a deploy treats an
    /// existing folder without an entry as a package nothing records).
    /// </summary>
    private async Task RestoreFetchedAsync(FetchRun run, PackageSource source, SourceState? previous)
    {
        var update = await _stateStore.UpdateAsync(state =>
        {
            if (previous is null)
                state.Sources.Remove(source.Name);
            else
                state.Sources[source.Name] = previous;
            return state;
        }, CancellationToken.None);

        run.AddWarnings(update.Warnings);
        if (!update.Saved)
            run.AddWarnings([update.Error ?? new OperationMessage(OperationCodes.StateNotSaved, "unknown reason")]);
    }

    private async Task SaveStateAsync(FetchRun run, PackageSource source, PickedPackage picked)
    {
        run.Begin(PackageFetchCodes.StepSaveState);
        var fetchedAt = _timeProvider.GetLocalNow();
        var fetchId = Guid.NewGuid().ToString("N");
        // Not cancellable: the target is already replaced and the state must describe it.
        var update = await _stateStore.UpdateAsync(state =>
        {
            state.Sources[source.Name] = new SourceState
            {
                Identity = picked.Identity, Version = picked.Version, FetchedAt = fetchedAt, FetchId = fetchId
            };
            return state;
        }, CancellationToken.None);

        run.AddWarnings(update.Warnings);
        if (update.Saved)
        {
            run.Finish(StepResult.Success);
            return;
        }

        run.Finish(StepResult.Warning);
        run.AddWarnings([update.Error ?? new OperationMessage(OperationCodes.StateNotSaved, "unknown reason")]);
        run.Report.Status = OperationStatus.Warning;
    }

    /// <summary>
    /// Handles what an earlier run of this source left behind (it held the same lock, so nobody uses it now):
    /// an old target parked in <c>previous</c> while the target is missing is moved back, the rest is removed.
    /// </summary>
    private static void RecoverOwnStaging(FetchRun run, string ownStaging, string targetPath)
    {
        if (!Directory.Exists(ownStaging))
            return;

        try
        {
            foreach (var runDirectory in Directory.EnumerateDirectories(ownStaging))
            {
                var previous = Path.Combine(runDirectory, PreviousDirectory);
                if (Directory.Exists(previous) && !Directory.Exists(targetPath) && !File.Exists(targetPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                    Directory.Move(previous, targetPath);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"ServicesChecker: cannot recover the staging directory {ownStaging}: {ex.Message}");
        }

        RemoveStaging(run, ownStaging);
    }

    /// <summary>
    /// Removes staging directories of sources that are no longer configured, but only when their lock is free
    /// (taken here for the time of the removal), so a run in another process is never disturbed. Directories of
    /// configured sources are left to the next fetch of that source, which can also recover its old target.
    /// </summary>
    private void RemoveAbandonedStaging(string stagingRoot, string ownStaging, MergedConfiguration configuration)
    {
        if (!Directory.Exists(stagingRoot))
            return;

        var configured = configuration.PackageSources
            .Select(s => StagingDirectoryName(s.Item.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        configured.Add(Path.GetFileName(ownStaging));
        var locks = Path.Combine(_fileSystem.GetAppDirectory(), ConfigurationFiles.LocksDirectoryName);

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(stagingRoot))
            {
                var name = Path.GetFileName(directory);
                if (configured.Contains(name) || !StagingNamePattern().IsMatch(name))
                    continue;

                Directory.CreateDirectory(locks);
                using var probe = LockFile.TryOpen(Path.Combine(locks, name + ".lock"));
                if (probe is null)
                    continue;
                if (!DirectoryTree.TryDelete(directory, out var error))
                    Trace.WriteLine($"ServicesChecker: cannot remove the abandoned staging directory {directory}: {error}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"ServicesChecker: cannot clean the staging directory {stagingRoot}: {ex.Message}");
        }
    }

    private static void RemoveStaging(FetchRun run, string ownStaging)
    {
        if (!DirectoryTree.TryDelete(ownStaging, out var error))
            run.AddWarnings([new OperationMessage(PackageFetchCodes.StagingNotRemoved, ownStaging, error ?? string.Empty)]);
    }

    [GeneratedRegex("^source-[a-z0-9_-]*-[0-9a-f]{16}$", RegexOptions.CultureInvariant)]
    private static partial Regex StagingNamePattern();

    // ---- report building ------------------------------------------------------------------------

    /// <summary>The run of a fetch, which also carries what was picked.</summary>
    private sealed class FetchRun(string sourceName, IProgress<OperationProgress>? progress, TimeProvider timeProvider)
        : OperationRun(PackageFetchCodes.Operation, sourceName, progress, timeProvider)
    {
        public string? Identity { get; set; }
        public string? Version { get; set; }
        public string? TargetPath { get; set; }
    }
}
