using ServicesChecker.Application.Interfaces.Services;

namespace ServicesChecker.Infrastructure.Configuration;

public sealed class SystemEnvironmentVariables : IEnvironmentVariables
{
    public string? Get(string name) => Environment.GetEnvironmentVariable(name);
}
