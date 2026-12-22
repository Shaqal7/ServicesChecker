using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Mcp.Formatting;

namespace ServicesChecker.Mcp;

/// <summary>
/// The behaviour of the seven MCP tools, independent of the MCP library. Every call:
/// <list type="bullet">
/// <item>is refused once the server shuts down (<see cref="McpCallTracker"/>), and otherwise keeps the process alive until it ends;</item>
/// <item>reloads the merged configuration (profile included) first;</item>
/// <item>accepts only names from that configuration (an unknown name is a tool error listing the available names, nothing runs);</item>
/// <item>is appended to the operation log as <c>mcp:&lt;tool&gt;</c> with its arguments and status, a cancelled call too. Fetch, deploy, update
/// and rollback log their own full report as well; the tool call entry does not repeat it.</item>
/// </list>
/// Operations that change something get a token that cannot be cancelled: a client that ends the session does not
/// cut a deployment short (the services themselves honour cancellation only before services are stopped anyway).
/// </summary>
public sealed class McpToolService
{
    private const string ShuttingDown = "The server is shutting down; the call was not run.";

    private readonly IMergedConfigurationService _configuration;
    private readonly IPackageFetchService _fetch;
    private readonly IDeploymentService _deployments;
    private readonly IWindowsServiceManager _services;
    private readonly IRestEndpointChecker _endpoints;
    private readonly IOperationLock _locks;
    private readonly IOperationLog _log;
    private readonly McpCallTracker _tracker;
    private readonly TimeProvider _time;
    private readonly McpToolOptions _options;

    public McpToolService(
        IMergedConfigurationService configuration,
        IPackageFetchService fetch,
        IDeploymentService deployments,
        IWindowsServiceManager services,
        IRestEndpointChecker endpoints,
        IOperationLock locks,
        IOperationLog log,
        McpCallTracker tracker,
        TimeProvider timeProvider,
        McpToolOptions options)
    {
        _configuration = configuration;
        _fetch = fetch;
        _deployments = deployments;
        _services = services;
        _endpoints = endpoints;
        _locks = locks;
        _log = log;
        _tracker = tracker;
        _time = timeProvider;
        _options = options;
    }

    public Task<McpToolResult> GetStatusAsync(CancellationToken cancellationToken = default) =>
        RunAsync(ToolNames.GetStatus, string.Empty, [], async configuration =>
        {
            var text = await StatusText.BuildAsync(configuration, _services, _endpoints, _fetch, _deployments, cancellationToken);
            return Outcome.Done(text);
        }, cancellationToken);

    public Task<McpToolResult> StartServiceAsync(string name) => ControlServiceAsync(ToolNames.StartService, name, start: true);

    public Task<McpToolResult> StopServiceAsync(string name) => ControlServiceAsync(ToolNames.StopService, name, start: false);

    public Task<McpToolResult> FetchPackagesAsync(IReadOnlyList<string>? names, bool force, IProgress<OperationProgress>? progress)
    {
        var requested = names?.Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [];
        string[] arguments = requested.Count == 0
            ? [$"force={Flag(force)}"]
            : [$"names={string.Join(",", requested)}", $"force={Flag(force)}"];

        return RunAsync(ToolNames.FetchPackages, string.Join(", ", requested), arguments, async configuration =>
        {
            var available = configuration.PackageSources.Select(s => s.Item.Name).ToList();
            IReadOnlyList<PackageFetchResult> results;
            if (requested.Count == 0)
            {
                if (available.Count == 0)
                    return Outcome.Done("No package sources are configured; nothing was fetched.", OperationStatus.NoChange);

                results = await _fetch.FetchAllAsync(force, progress, CancellationToken.None);
            }
            else
            {
                var resolved = new List<string>();
                foreach (var name in requested)
                {
                    var match = Find(available, name);
                    if (match is null)
                        return Outcome.Error(UnknownName("package source", "package sources", name, available));
                    if (!resolved.Contains(match, StringComparer.OrdinalIgnoreCase))
                        resolved.Add(match);
                }

                var list = new List<PackageFetchResult>();
                foreach (var source in resolved)
                    list.Add(await _fetch.FetchAsync(source, force, progress, CancellationToken.None));
                results = list;
            }

            var reports = results.Select(r => r.Report).ToList();
            var status = Combine(reports.Select(r => r.Status));
            var text = string.Join(Environment.NewLine + Environment.NewLine, reports.Select(ReportTextFormatter.Report));
            return new Outcome(new McpToolResult(text, IsFailure(status)), status, [], []);
        });
    }

    public Task<McpToolResult> DeployAsync(string name, bool force, IProgress<OperationProgress>? progress) =>
        RunDeploymentAsync(ToolNames.Deploy, name, [$"name={name}", $"force={Flag(force)}"],
            deployment => _deployments.DeployAsync(deployment, force, progress: progress, cancellationToken: CancellationToken.None));

    public Task<McpToolResult> UpdateAsync(string name, bool force, IProgress<OperationProgress>? progress) =>
        RunDeploymentAsync(ToolNames.Update, name, [$"name={name}", $"force={Flag(force)}"],
            deployment => _deployments.UpdateAsync(deployment, force, progress, CancellationToken.None));

    public Task<McpToolResult> RollbackAsync(string name, IProgress<OperationProgress>? progress) =>
        RunDeploymentAsync(ToolNames.Rollback, name, [$"name={name}"],
            deployment => _deployments.RollbackAsync(deployment, progress, CancellationToken.None));

    private Task<McpToolResult> RunDeploymentAsync(string tool, string name, string[] arguments, Func<string, Task<OperationReport>> operation) =>
        RunAsync(tool, name, arguments, async configuration =>
        {
            var available = configuration.Deployments.Select(d => d.Item.Name).ToList();
            var deployment = Find(available, name);
            if (deployment is null)
                return Outcome.Error(UnknownName("deployment", "deployments", name, available));

            var report = await operation(deployment);
            return new Outcome(new McpToolResult(ReportTextFormatter.Report(report), IsFailure(report.Status)), report.Status, [], []);
        });

    private Task<McpToolResult> ControlServiceAsync(string tool, string name, bool start) =>
        RunAsync(tool, name, [$"name={name}"], async configuration =>
        {
            var windowsServices = configuration.Services
                .Where(s => s.Item.Type == ServiceType.WindowsService)
                .Select(s => s.Item.Name)
                .ToList();
            var service = Find(windowsServices, name);
            if (service is null)
            {
                var isEndpoint = configuration.Services.Any(s =>
                    s.Item.Type == ServiceType.RestEndpoint && string.Equals(s.Item.Name, name, StringComparison.OrdinalIgnoreCase));
                var error = isEndpoint
                    ? $"\"{name}\" is a REST endpoint; only Windows services can be started or stopped. Available Windows services: {List(windowsServices)}."
                    : UnknownName("Windows service", "Windows services", name, windowsServices);
                return Outcome.Error(error);
            }

            // A deployment that stops this service must not run while the service is controlled from here.
            var scopes = configuration.Deployments
                .Where(d => d.Item.StopServices.Any(s => string.Equals(s, service, StringComparison.OrdinalIgnoreCase)))
                .Select(d => OperationScope.Deployment(d.Item.Name))
                .ToArray();
            IOperationLockHandle? handle = null;
            if (scopes.Length > 0)
            {
                var acquired = _locks.TryAcquire(scopes);
                if (!acquired.Acquired)
                    return Outcome.Error(ReportTextFormatter.Message(acquired.Error!), acquired.Error!);
                handle = acquired.Handle;
            }

            using (handle)
            {
                var stepStarted = _time.GetLocalNow();
                var result = start
                    ? await _services.TryStartAsync(service, _options.ServiceControlTimeout, CancellationToken.None)
                    : await _services.TryStopAsync(service, _options.ServiceControlTimeout, CancellationToken.None);
                var step = new OperationStep(
                    start ? DeploymentCodes.StepStartService : DeploymentCodes.StepStopService,
                    [service], stepStarted, _time.GetLocalNow() - stepStarted,
                    result.Succeeded ? StepResult.Success : StepResult.Failed);
                var status = await CurrentStatusAsync(service);

                if (result.Succeeded)
                {
                    var done = $"Service \"{service}\" {(start ? "started" : "stopped")}. Current status: {status}.";
                    return new Outcome(new McpToolResult(done, false), OperationStatus.Success, [step], []);
                }

                var message = ControlError(service, result, start);
                var text = ReportTextFormatter.Message(message);
                if (!string.IsNullOrWhiteSpace(result.Message) && !text.Contains(result.Message, StringComparison.Ordinal))
                    text += $" Reason: {result.Message}";
                text += $" Current status: {status}.";
                return new Outcome(new McpToolResult(text, true), OperationStatus.Failed, [step], [message]);
            }
        });

    private async Task<McpToolResult> RunAsync(
        string tool,
        string target,
        IReadOnlyList<string> arguments,
        Func<MergedConfiguration, Task<Outcome>> body,
        CancellationToken cancellationToken = default)
    {
        var started = _time.GetLocalNow();
        using var call = _tracker.TryBegin();

        Outcome outcome;
        if (call is null)
        {
            outcome = Outcome.Error(ShuttingDown);
        }
        else
        {
            try
            {
                var configuration = await _configuration.GetAsync(refreshProfile: true, cancellationToken);
                outcome = await body(configuration);
            }
            catch (OperationCanceledException)
            {
                // A cancelled call is logged too; the cancellation itself goes back to the MCP library.
                var cancelled = new OperationMessage(DeploymentCodes.Cancelled, []);
                await LogCallAsync(tool, target, arguments, started, Outcome.Error(ReportTextFormatter.Message(cancelled), cancelled));
                throw;
            }
            catch (Exception ex)
            {
                outcome = Outcome.Error(ReportTextFormatter.Message(new OperationMessage(DeploymentCodes.UnexpectedError, ex.Message)));
            }
        }

        await LogCallAsync(tool, target, arguments, started, outcome);
        return outcome.Result;
    }

    private Task LogCallAsync(string tool, string target, IReadOnlyList<string> arguments, DateTimeOffset started, Outcome outcome)
    {
        var finished = _time.GetLocalNow();
        var callResult = outcome.Status switch
        {
            OperationStatus.Failed or OperationStatus.RolledBack => StepResult.Failed,
            OperationStatus.Warning => StepResult.Warning,
            OperationStatus.NoChange => StepResult.Skipped,
            _ => StepResult.Success
        };

        return _log.AppendAsync(new OperationReport
        {
            Operation = McpCodes.ToolCallPrefix + tool,
            Target = target,
            Status = outcome.Status,
            StartedAt = started,
            FinishedAt = finished,
            Steps = [new OperationStep(McpCodes.StepCall, arguments, started, finished - started, callResult), .. outcome.Steps],
            Errors = [.. outcome.Errors]
        });
    }

    private async Task<ServiceStatus> CurrentStatusAsync(string service)
    {
        try
        {
            return await _services.GetStatusAsync(service, CancellationToken.None);
        }
        catch (Exception)
        {
            return ServiceStatus.Unknown;
        }
    }

    private static OperationMessage ControlError(string service, ServiceControlResult result, bool start) => result.Outcome switch
    {
        ServiceControlOutcome.NotFound => new OperationMessage(DeploymentCodes.ServiceNotFound, service),
        ServiceControlOutcome.AccessDenied => new OperationMessage(DeploymentCodes.AdminRightsRequired, service),
        ServiceControlOutcome.Timeout when start => new OperationMessage(DeploymentCodes.ServiceNotStarted, service, result.Message ?? "timeout"),
        ServiceControlOutcome.Timeout => new OperationMessage(DeploymentCodes.ServiceStopTimeout, service),
        _ => new OperationMessage(DeploymentCodes.ServiceControlFailed, service, result.Message ?? string.Empty)
    };

    private static string? Find(IEnumerable<string> names, string name) =>
        names.FirstOrDefault(n => string.Equals(n, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string UnknownName(string kind, string kindPlural, string name, IReadOnlyList<string> available) =>
        $"Unknown {kind} \"{name}\": only names from the configuration are accepted. Available {kindPlural}: {List(available)}.";

    private static string List(IReadOnlyList<string> names) => names.Count == 0 ? "none" : string.Join(", ", names);

    private static string Flag(bool value) => value ? "true" : "false";

    private static bool IsFailure(OperationStatus status) => status is OperationStatus.Failed or OperationStatus.RolledBack;

    private static OperationStatus Combine(IEnumerable<OperationStatus> statuses)
    {
        var all = statuses.ToList();
        if (all.Any(IsFailure))
            return OperationStatus.Failed;
        if (all.Contains(OperationStatus.Warning))
            return OperationStatus.Warning;
        return all.Contains(OperationStatus.Success) ? OperationStatus.Success : OperationStatus.NoChange;
    }

    /// <summary>What a call produced: the result for the client and what goes to the tool call log entry.</summary>
    private sealed record Outcome(
        McpToolResult Result,
        OperationStatus Status,
        IReadOnlyList<OperationStep> Steps,
        IReadOnlyList<OperationMessage> Errors)
    {
        public static Outcome Done(string text, OperationStatus status = OperationStatus.Success) =>
            new(new McpToolResult(text, false), status, [], []);

        public static Outcome Error(string text, OperationMessage? error = null) =>
            new(new McpToolResult(text, true), OperationStatus.Failed, [], [error ?? new OperationMessage(McpCodes.ToolError, text)]);
    }
}
