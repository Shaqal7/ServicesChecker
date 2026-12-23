namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Reads environment variables.
/// </summary>
public interface IEnvironmentVariables
{
    string? Get(string name);
}
