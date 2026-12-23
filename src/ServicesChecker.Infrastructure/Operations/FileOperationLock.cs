using System.Security.Cryptography;
using System.Text;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// Operation locks as files in <c>locks</c> next to the executable, one per scope, held open with
/// <see cref="FileShare.None"/>. Unlike a named mutex the handle has no thread affinity (it can be
/// released after an <c>await</c> on another thread) and is not recursive (a second acquire in the same
/// process is refused), and the operating system releases it when the process dies.
/// </summary>
public sealed class FileOperationLock : IOperationLock
{
    private const int MaxReadableNameLength = 32;
    private readonly IFileSystemService _fileSystem;

    public FileOperationLock(IFileSystemService fileSystem)
    {
        _fileSystem = fileSystem;
    }

    public OperationLockResult TryAcquire(params OperationScope[] scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        if (scopes.Length == 0)
            throw new ArgumentException("At least one scope is required.", nameof(scopes));

        // One order for every caller: of two processes taking the same pair, one fails on the first scope
        // instead of each taking one and both failing.
        var ordered = scopes
            .Distinct()
            .OrderBy(s => s.Kind)
            .ThenBy(s => s.Name.ToUpperInvariant(), StringComparer.Ordinal)
            .ToList();

        var directory = Path.Combine(_fileSystem.GetAppDirectory(), ConfigurationFiles.LocksDirectoryName);
        var held = new List<FileStream>(ordered.Count);
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var scope in ordered)
            {
                FileStream? stream;
                try
                {
                    stream = LockFile.TryOpen(Path.Combine(directory, FileNameFor(scope)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Release(held);
                    return OperationLockResult.Failure(new OperationMessage(OperationCodes.LockUnavailable, scope.ToString(), ex.Message));
                }

                if (stream is null)
                {
                    Release(held);
                    return OperationLockResult.Failure(new OperationMessage(OperationCodes.OperationInProgress, scope.Name));
                }

                held.Add(stream);
            }

            return OperationLockResult.Success(new Handle(ordered, held));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Release(held);
            return OperationLockResult.Failure(new OperationMessage(OperationCodes.LockUnavailable, ordered[0].ToString(), ex.Message));
        }
        catch
        {
            Release(held);
            throw;
        }
    }

    /// <summary>
    /// A file name that is safe for any item name: a readable part limited to <c>[a-z0-9_-]</c> plus a
    /// hash of the upper-cased name, so names that differ only in case share a lock and long or exotic
    /// names never collide or leave the directory.
    /// </summary>
    internal static string FileNameFor(OperationScope scope)
    {
        var kind = scope.Kind == OperationScopeKind.Source ? "source" : "deployment";
        var readable = new StringBuilder(MaxReadableNameLength);
        foreach (var c in scope.Name.ToLowerInvariant())
        {
            if (readable.Length == MaxReadableNameLength)
                break;
            readable.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' ? c : '_');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(scope.Name.ToUpperInvariant()));
        return $"{kind}-{readable}-{Convert.ToHexStringLower(hash, 0, 8)}.lock";
    }

    private static void Release(List<FileStream> streams)
    {
        foreach (var stream in streams)
            stream.Dispose();
        streams.Clear();
    }

    private sealed class Handle : IOperationLockHandle
    {
        private List<FileStream>? _streams;

        public Handle(IReadOnlyList<OperationScope> scopes, List<FileStream> streams)
        {
            Scopes = scopes;
            _streams = streams;
        }

        public IReadOnlyList<OperationScope> Scopes { get; }

        public bool IsReleased => Volatile.Read(ref _streams) is null;

        public bool Holds(OperationScope scope) => !IsReleased && Scopes.Contains(scope);

        public void Dispose()
        {
            var streams = Interlocked.Exchange(ref _streams, null);
            if (streams is null)
                return;
            foreach (var stream in streams)
                stream.Dispose();
        }
    }
}
