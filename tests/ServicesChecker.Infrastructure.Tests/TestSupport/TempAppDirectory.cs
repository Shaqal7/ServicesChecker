using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Infrastructure.Tests.TestSupport;

/// <summary>
/// A real temporary application directory plus a file system service that points at it.
/// </summary>
public sealed class TempAppDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sc_cfg_{Guid.NewGuid():N}");
    public IFileSystemService FileSystem { get; }

    public TempAppDirectory()
    {
        Directory.CreateDirectory(Path);
        FileSystem = new DirectoryFileSystem(Path);
    }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Write(string name, string content)
    {
        var full = File(name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content);
    }

    public string Read(string name) => System.IO.File.ReadAllText(File(name));

    public void Dispose()
    {
        if (Directory.Exists(Path))
            Directory.Delete(Path, true);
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
