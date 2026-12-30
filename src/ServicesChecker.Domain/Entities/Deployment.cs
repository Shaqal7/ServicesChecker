namespace ServicesChecker.Domain.Entities;

/// <summary>
/// Describes how a downloaded package is deployed into an installation directory.
/// </summary>
public class Deployment
{
    public string Name { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public string InstallDir { get; set; } = string.Empty;
    /// <summary>Programs running from <see cref="InstallDir"/> that are closed before the services are stopped.</summary>
    public List<string> CloseProcesses { get; set; } = [];
    public List<string> StopServices { get; set; } = [];
    public int StopTimeoutSeconds { get; set; } = 120;
    public List<string> KillOnStopTimeout { get; set; } = [];
    public List<string> ExcludeDirs { get; set; } = [];
    public List<string> ExcludeFiles { get; set; } = [];
    public List<string> CompareFiles { get; set; } = [];
    public PostDeployCommand? PostDeploy { get; set; }
    public int StartTimeoutSeconds { get; set; } = 120;
    public List<string> VerifyEndpoints { get; set; } = [];
    public int VerifyTimeoutSeconds { get; set; } = 120;
    public int KeepBackups { get; set; } = 2;
}

/// <summary>
/// Command executed after the files are copied (working directory = install directory).
/// </summary>
public class PostDeployCommand
{
    public string Command { get; set; } = string.Empty;
    public string? Args { get; set; }
    public int TimeoutSeconds { get; set; } = 600;
}
