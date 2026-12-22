using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Mcp.Tests.TestSupport;

/// <summary>A real temporary directory plus a file system service whose application directory is that directory.</summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Directory.CreateDirectory(Path);
        FileSystem = new DirectoryFileSystem(Path);
    }

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sc_mcp_{Guid.NewGuid():N}");

    public IFileSystemService FileSystem { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string Write(string relativePath, string content)
    {
        var full = Combine(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        for (var attempt = 0; attempt < 20 && Directory.Exists(Path); attempt++)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A process that just exited may still hold a file for a moment.
                Thread.Sleep(100);
            }
        }
    }

    private sealed class DirectoryFileSystem(string appDirectory) : IFileSystemService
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
}
