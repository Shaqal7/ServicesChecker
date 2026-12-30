using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Mcp.Formatting;

namespace ServicesChecker.Mcp;

/// <summary>Names of the MCP tools.</summary>
public static class ToolNames
{
    public const string GetStatus = "get_status";
    public const string StartService = "start_service";
    public const string StopService = "stop_service";
    public const string FetchPackages = "fetch_packages";
    public const string Deploy = "deploy";
    public const string Update = "update";
    public const string Rollback = "rollback";
}

/// <summary>
/// The seven MCP tools: a thin adapter from the MCP library to <see cref="McpToolService"/>. Arguments are only names
/// from the merged configuration and flags; no tool takes a path, a command or a process name. Tools that change
/// something are marked destructive. Progress of long operations is sent as progress notifications when the client
/// asked for them (a progress token in the request).
/// </summary>
[McpServerToolType]
public sealed class ServicesCheckerTools(McpToolService service)
{
    private const string NameOfDeployment = "Name of a deployment from the configuration (see get_status).";

    [McpServerTool(Name = ToolNames.GetStatus, Title = "Get status", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Shows the merged configuration (team profile and local files) with live state: Windows services and REST "
                 + "endpoints with their status, configured log files (name and path, not their content), package sources with "
                 + "the fetched version, deployments with the deployed and "
                 + "fetched version and whether a newer package is fetched (read from the deploy state, without accessing the "
                 + "sources), the profile state and rejected configuration entries. Every item shows where it comes from.")]
    public async Task<CallToolResult> GetStatusAsync(CancellationToken cancellationToken = default) =>
        ToResult(await service.GetStatusAsync(cancellationToken));

    [McpServerTool(Name = ToolNames.StartService, Title = "Start a Windows service", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Starts a Windows service from the configuration and returns its status afterwards. Only Windows services "
                 + "listed by get_status are accepted (REST endpoints cannot be started). Refused while an operation runs on "
                 + "a deployment that stops this service.")]
    public async Task<CallToolResult> StartServiceAsync(
        [Description("Name of a Windows service from the configuration.")] string name) =>
        ToResult(await service.StartServiceAsync(name));

    [McpServerTool(Name = ToolNames.StopService, Title = "Stop a Windows service", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Stops a Windows service from the configuration and returns its status afterwards. Only Windows services "
                 + "listed by get_status are accepted (REST endpoints cannot be stopped). Refused while an operation runs on "
                 + "a deployment that stops this service.")]
    public async Task<CallToolResult> StopServiceAsync(
        [Description("Name of a Windows service from the configuration.")] string name) =>
        ToResult(await service.StopServiceAsync(name));

    [McpServerTool(Name = ToolNames.FetchPackages, Title = "Fetch packages", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Fetches packages from their configured sources into the working folder, replacing the previously fetched "
                 + "package of each source only after full success. Returns one report per source.")]
    public async Task<CallToolResult> FetchPackagesAsync(
        [Description("Names of package sources from the configuration; omit to fetch every source.")] string[]? names = null,
        [Description("Fetch again even when the newest package is already fetched.")] bool force = false,
        IProgress<ProgressNotificationValue>? progress = null) =>
        ToResult(await service.FetchPackagesAsync(names, force, Forward(progress)));

    [McpServerTool(Name = ToolNames.Deploy, Title = "Deploy a package", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Deploys the fetched package of a configured deployment: closes its configured programs (unsaved work in them is "
                 + "lost), stops its services, backs up and copies the files, "
                 + "runs the post-deploy command, starts the services and checks the endpoints. Returns the operation report. "
                 + "Once started, the operation always runs to its end.")]
    public async Task<CallToolResult> DeployAsync(
        [Description(NameOfDeployment)] string name,
        [Description("Deploy even when the fetched package is the one deployed last.")] bool force = false,
        IProgress<ProgressNotificationValue>? progress = null) =>
        ToResult(await service.DeployAsync(name, force, Forward(progress)));

    [McpServerTool(Name = ToolNames.Update, Title = "Fetch and deploy", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Fetches the package source of a configured deployment and deploys it in one operation, closing its configured "
                 + "programs (unsaved work in them is lost) and stopping its services. Returns one report "
                 + "with the steps of both parts; no change when the package is up to date and already deployed.")]
    public async Task<CallToolResult> UpdateAsync(
        [Description(NameOfDeployment)] string name,
        [Description("Fetch and deploy even when nothing changed.")] bool force = false,
        IProgress<ProgressNotificationValue>? progress = null) =>
        ToResult(await service.UpdateAsync(name, force, Forward(progress)));

    [McpServerTool(Name = ToolNames.Rollback, Title = "Roll back a deployment", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Restores the installation of a configured deployment from its latest backup (also one left by an unfinished "
                 + "run) and removes that backup. Closes the configured programs (unsaved work in them is lost) and stops the "
                 + "services first. Returns the operation report.")]
    public async Task<CallToolResult> RollbackAsync(
        [Description(NameOfDeployment)] string name,
        IProgress<ProgressNotificationValue>? progress = null) =>
        ToResult(await service.RollbackAsync(name, Forward(progress)));

    private static CallToolResult ToResult(McpToolResult result) => new()
    {
        Content = [new TextContentBlock { Text = result.Text }],
        IsError = result.IsError
    };

    private static IProgress<OperationProgress>? Forward(IProgress<ProgressNotificationValue>? progress) =>
        progress is null ? null : new ProgressForwarder(progress);

    /// <summary>Turns operation progress into numbered progress notifications with an English message.</summary>
    private sealed class ProgressForwarder(IProgress<ProgressNotificationValue> target) : IProgress<OperationProgress>
    {
        private int _count;

        public void Report(OperationProgress value)
        {
            var message = ReportTextFormatter.Progress(value.Code, value.Arguments);
            target.Report(new ProgressNotificationValue
            {
                Progress = Interlocked.Increment(ref _count),
                Message = string.IsNullOrEmpty(value.Target) ? message : $"{DisplayText.Escape(value.Target)}: {message}"
            });
        }
    }
}
