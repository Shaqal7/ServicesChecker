namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Reads the profile file text. Kept behind an abstraction so a slow network share can be simulated in tests.
/// </summary>
public interface IProfileReader
{
    Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default);
}
