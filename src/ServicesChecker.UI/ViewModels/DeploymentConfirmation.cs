using System.Globalization;
using System.Text.Json;
using ServicesChecker.Domain.Entities;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

/// <summary>What the user confirms before an operation that stops services.</summary>
public sealed class DeploymentConfirmation
{
    public DeploymentConfirmation(DeploymentItemViewModel item, DeploymentAction action)
    {
        Item = item;
        Action = action;
        Force = item.Force && action != DeploymentAction.Rollback;

        var title = action switch
        {
            DeploymentAction.Update => Strings.PackagesConfirmUpdate,
            DeploymentAction.Deploy => Strings.PackagesConfirmDeploy,
            _ => Strings.PackagesConfirmRollback
        };
        Title = string.Format(CultureInfo.CurrentCulture, title, item.Name);
        Fingerprint = item.Fingerprint;
        Services = [.. item.Configuration.StopServices];
        InstallDirText = string.Format(CultureInfo.CurrentCulture, Strings.PackagesConfirmInstallDir, item.Configuration.InstallDir);

        if (item.Configuration.KillOnStopTimeout is { Count: > 0 } processes)
        {
            KillText = string.Format(
                CultureInfo.CurrentCulture, Strings.PackagesConfirmKill, string.Join(", ", processes));
        }

        // A deploy copies the package fetched into the working folder, an update fetches the source first,
        // a rollback restores the backup and reads neither.
        if (action == DeploymentAction.Deploy)
        {
            Package = item.FetchedIdentity ?? string.Empty;
            SourceText = string.Format(
                CultureInfo.CurrentCulture, Strings.PackagesConfirmFetchedPackage, item.FetchedVersion, item.SourceLocation);
        }
        else if (action == DeploymentAction.Update && item.SourceLocation is { } location)
        {
            SourceText = string.Format(CultureInfo.CurrentCulture, Strings.PackagesConfirmSource, location);
        }

        // A rollback does not run the post-deploy command.
        if (action != DeploymentAction.Rollback && item.Configuration.PostDeploy is { } command)
        {
            CommandLine = $"{command.Command} {command.Args}".TrimEnd();
            CommandText = string.Format(CultureInfo.CurrentCulture, Strings.PackagesConfirmCommand, CommandLine);
        }
    }

    public DeploymentItemViewModel Item { get; }
    public DeploymentAction Action { get; }
    public bool Force { get; }
    public string Title { get; }
    public IReadOnlyList<string> Services { get; }
    public bool HasServices => Services.Count > 0;
    public string? CommandLine { get; }
    public string? CommandText { get; }
    public string InstallDirText { get; }
    public string? KillText { get; }
    public string? SourceText { get; }

    /// <summary>
    /// For a deploy, the identity of the fetched package shown (empty when nothing was fetched); the deployment
    /// runs only while it is still the fetched one. Null for an update and a rollback.
    /// </summary>
    public string? Package { get; }

    /// <summary>True while the confirmation still describes <see cref="Item"/> as it is now.</summary>
    public bool IsCurrent =>
        Fingerprint == Item.Fingerprint && (Package is null || Package == (Item.FetchedIdentity ?? string.Empty));

    /// <summary>The configuration this confirmation was built from; see <see cref="FingerprintOf"/>.</summary>
    public string Fingerprint { get; }

    /// <summary>
    /// Everything configured that decides what a confirmed operation does: the whole deployment entry, its
    /// package source and the working folder. A confirmation is valid only while this stays the same.
    /// </summary>
    public static string FingerprintOf(Deployment deployment, PackageSource? source, string? packagesRoot) =>
        JsonSerializer.Serialize(new { deployment, source, packagesRoot });

    /// <summary>The fingerprint of the named deployment in <paramref name="configuration"/>; null when it is gone.</summary>
    public static string? FingerprintOf(MergedConfiguration configuration, string deploymentName)
    {
        var deployment = configuration.Deployments
            .Select(d => d.Item)
            .FirstOrDefault(d => d.Name.Equals(deploymentName, StringComparison.OrdinalIgnoreCase));
        return deployment is null
            ? null
            : FingerprintOf(deployment, SourceOf(configuration, deployment), configuration.PackagesRoot);
    }

    public static PackageSource? SourceOf(MergedConfiguration configuration, Deployment deployment) =>
        configuration.PackageSources
            .Select(s => s.Item)
            .FirstOrDefault(s => s.Name.Equals(deployment.From, StringComparison.OrdinalIgnoreCase));
}
