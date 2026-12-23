using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Persistence;

/// <summary>
/// Reads <c>packages.json</c>. The file is edited by hand, so the repository never writes it.
/// </summary>
public class JsonPackagesConfigRepository : IPackagesConfigRepository
{
    private readonly IFileSystemService _fileSystem;
    private readonly string _filePath;

    public JsonPackagesConfigRepository(IFileSystemService fileSystem)
    {
        _fileSystem = fileSystem;
        _filePath = Path.Combine(_fileSystem.GetAppDirectory(), ConfigurationFiles.Packages);
    }

    public async Task<PackagesFileContent> GetAsync(CancellationToken cancellationToken = default)
    {
        if (!_fileSystem.FileExists(_filePath))
            return new PackagesFileContent([], [], []);

        string json;
        try
        {
            json = await _fileSystem.ReadAllTextAsync(_filePath, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure($"cannot read the file: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(json))
            return new PackagesFileContent([], [], []);

        var parsed = ConfigurationParser.ParsePackagesFile(json, ConfigurationFiles.Packages);
        return parsed.Content is null
            ? Failure(parsed.FailureReason ?? "the file is invalid")
            : new PackagesFileContent(parsed.Content.PackageSources, parsed.Content.Deployments, parsed.Problems);
    }

    private static PackagesFileContent Failure(string reason) =>
        new([], [], [new ConfigProblem(ConfigurationFiles.Packages, ConfigProblem.WholeFileEntry, reason)]);
}
