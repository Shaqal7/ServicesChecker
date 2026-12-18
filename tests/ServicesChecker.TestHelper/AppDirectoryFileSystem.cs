using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.TestHelper;

/// <summary>The real file system with the application directory moved to a test directory.</summary>
internal sealed class AppDirectoryFileSystem(string appDirectory) : IFileSystemService
{
    private readonly FileSystemService _inner = new();

    public bool FileExists(string path) => _inner.FileExists(path);
    public long GetFileSize(string path) => _inner.GetFileSize(path);
    public DateTime? GetLastModified(string path) => _inner.GetLastModified(path);
    public Task DeleteFileAsync(string path, CancellationToken cancellationToken = default) => _inner.DeleteFileAsync(path, cancellationToken);
    public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) => _inner.ReadAllTextAsync(path, cancellationToken);
    public Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default) => _inner.WriteAllTextAsync(path, content, cancellationToken);
    public DiskSpaceInfo? GetDiskSpaceInfo(string path) => _inner.GetDiskSpaceInfo(path);
    public string GetAppDirectory() => appDirectory;
}
