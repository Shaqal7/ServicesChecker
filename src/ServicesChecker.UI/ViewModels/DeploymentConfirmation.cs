using System.Globalization;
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
        Services = [.. item.Configuration.StopServices];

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

    /// <summary>Whether the user would read the same as in <paramref name="other"/>.</summary>
    public bool Describes(DeploymentConfirmation other) =>
        CommandLine == other.CommandLine && Services.SequenceEqual(other.Services);
}
