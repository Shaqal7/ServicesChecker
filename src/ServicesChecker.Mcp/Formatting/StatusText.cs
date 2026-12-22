using System.Globalization;
using System.Text;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Mcp.Formatting;

/// <summary>
/// The English text of <c>get_status</c>: profile state, working folder, services and endpoints with their live
/// status, log files (name and path only, never their content), package sources and deployments with the versions
/// from the deploy state (no access to the sources), and rejected configuration entries. Each item shows where it
/// comes from. Configured and reported values are written through <see cref="DisplayText.Escape"/>.
/// </summary>
internal static class StatusText
{
    public static async Task<string> BuildAsync(
        MergedConfiguration configuration,
        IWindowsServiceManager services,
        IRestEndpointChecker endpoints,
        IPackageFetchService fetch,
        IDeploymentService deployments,
        CancellationToken cancellationToken)
    {
        var serviceStatuses = Task.WhenAll(configuration.Services.Select(s => ServiceStatusAsync(s.Item, services, endpoints, cancellationToken)));
        var fetched = Task.WhenAll(configuration.PackageSources.Select(s => fetch.GetFetchedAsync(s.Item.Name, cancellationToken)));
        var infos = Task.WhenAll(configuration.Deployments.Select(d => deployments.GetInfoAsync(d.Item.Name, cancellationToken)));

        var text = new StringBuilder();
        AppendValueLine(text, ProfileLine(configuration.Profile));
        AppendValueLine(text, configuration.PackagesRoot is { } root
            ? $"Working folder: {root}"
            : ReportTextFormatter.Text("PackagesRootMissing"));

        if (configuration.Services.Count == 0 && configuration.LogFiles.Count == 0
            && configuration.PackageSources.Count == 0 && configuration.Deployments.Count == 0)
        {
            text.AppendLine("Nothing is configured: no services, log files, package sources or deployments. "
                            + "Set a profile path or add configuration files next to ServicesChecker.exe.");
        }

        var statuses = await serviceStatuses;
        AppendSection(text, "Services", configuration.Services.Select((s, i) =>
            $"{s.Item.Name} [{Origin(s.Origin)}]: {statuses[i]} ({(s.Item.Type == ServiceType.RestEndpoint ? "REST endpoint" : "Windows service")})"));

        AppendSection(text, "Log files", configuration.LogFiles.Select(l =>
            $"{LogName(l.Item)} [{Origin(l.Origin)}]: {l.Item.FilePath}"));

        var sources = await fetched;
        AppendSection(text, "Package sources", configuration.PackageSources.Select((s, i) =>
            $"{s.Item.Name} [{Origin(s.Origin)}]: {SourceState(sources[i])}"));

        var deploymentInfos = await infos;
        AppendSection(text, "Deployments", configuration.Deployments.Select((d, i) =>
            $"{d.Item.Name} [{Origin(d.Origin)}] from {d.Item.From}: {DeploymentState(deploymentInfos[i])}"));

        AppendSection(text, "Rejected configuration entries", configuration.Problems.Select(p =>
            ReportTextFormatter.Text("ConfigProblemFormat", p.File, p.Entry, p.Reason)));

        return text.ToString().TrimEnd();
    }

    private static async Task<ServiceStatus> ServiceStatusAsync(
        ServiceInfo service, IWindowsServiceManager services, IRestEndpointChecker endpoints, CancellationToken cancellationToken)
    {
        try
        {
            return service.Type == ServiceType.RestEndpoint
                ? await endpoints.CheckHealthAsync(service.Name, cancellationToken)
                : await services.GetStatusAsync(service.Name, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ServiceStatus.Unknown;
        }
    }

    private static string ProfileLine(ProfileLoadResult profile)
    {
        var line = profile.State switch
        {
            ProfileState.Loaded => ReportTextFormatter.Text("ProfileStateLoaded", profile.Path ?? string.Empty)
                                   + (profile.PathFromEnvironment ? " (path from the environment variable)" : string.Empty),
            ProfileState.Cached => ReportTextFormatter.Text("ProfileStateCached", profile.Reason ?? string.Empty, Time(profile.CachedAtUtc)),
            ProfileState.Unavailable => ReportTextFormatter.Text("ProfileStateUnavailable", profile.Reason ?? string.Empty)
                                        + " Only the local configuration is used.",
            _ => ReportTextFormatter.Text("ProfileStateNone")
        };
        return "Profile: " + line;
    }

    /// <summary>The configured name of a log file; the file name of its path when the entry has none.</summary>
    private static string LogName(LogFileInfo log) =>
        string.IsNullOrWhiteSpace(log.FileName) ? Path.GetFileName(log.FilePath) : log.FileName;

    private static string SourceState(FetchedPackageInfo? info)
    {
        if (info?.FetchedAt is null)
            return ReportTextFormatter.Text("PackagesNotFetched");

        var state = $"fetched {Version(info.Version)} at {Time(info.FetchedAt)}";
        if (!info.FolderExists)
            state += "; " + ReportTextFormatter.Text("PackagesFolderMissing");
        return state;
    }

    private static string DeploymentState(DeploymentInfo? info)
    {
        if (info is null)
            return "no state";

        var parts = new List<string>
        {
            info.DeployedAt is null ? "never deployed" : $"deployed {Version(info.DeployedVersion)} at {Time(info.DeployedAt)}"
        };
        if (info.InstalledVersion is not null && (!info.InstalledSucceeded || info.InstalledVersion != info.DeployedVersion))
            parts.Add($"installed {info.InstalledVersion}{(info.InstalledSucceeded ? string.Empty : " (run not successful)")}");
        parts.Add(info.FetchedAt is null ? ReportTextFormatter.Text("PackagesNotFetched") : $"fetched {Version(info.FetchedVersion)}");
        if (info.NewerFetched)
            parts.Add(ReportTextFormatter.Text("PackagesNewer"));
        if (info.PendingBackup)
            parts.Add(ReportTextFormatter.Text("PackagesNeedsRollback"));
        parts.Add($"backups: {info.BackupCount}");
        return string.Join("; ", parts);
    }

    private static void AppendSection(StringBuilder text, string header, IEnumerable<string> lines)
    {
        var items = lines.ToList();
        if (items.Count == 0)
        {
            text.AppendLine($"{header}: none");
            return;
        }

        text.AppendLine($"{header} ({items.Count}):");
        foreach (var item in items)
            AppendValueLine(text, "- " + item);
    }

    /// <summary>Every line that carries a value goes through here: a value cannot break out of its line.</summary>
    private static void AppendValueLine(StringBuilder text, string line) => text.AppendLine(DisplayText.Escape(line));

    private static string Origin(ItemOrigin origin) => origin switch
    {
        ItemOrigin.Profile => ReportTextFormatter.Text("OriginProfile"),
        ItemOrigin.LocalOverride => ReportTextFormatter.Text("OriginLocalOverride"),
        _ => ReportTextFormatter.Text("OriginLocal")
    };

    private static string Version(string? version) => string.IsNullOrEmpty(version) ? "(no version)" : version;

    private static string Time(DateTimeOffset? time) =>
        time?.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture) ?? "(unknown time)";

    private static string Time(DateTime? utc) =>
        utc is null ? "(unknown time)" : Time(new DateTimeOffset(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc)));
}
