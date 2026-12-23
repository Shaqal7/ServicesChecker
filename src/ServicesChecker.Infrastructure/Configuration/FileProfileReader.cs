using ServicesChecker.Application.Interfaces.Services;

namespace ServicesChecker.Infrastructure.Configuration;

public sealed class FileProfileReader : IProfileReader
{
    public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) =>
        File.ReadAllTextAsync(path, cancellationToken);
}
