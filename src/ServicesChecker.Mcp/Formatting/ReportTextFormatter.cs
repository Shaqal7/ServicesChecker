using System.Globalization;
using System.Resources;
using System.Text;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Mcp.Formatting;

/// <summary>
/// English texts of operation reports for MCP tool results. The texts are the <c>Operation_</c>, <c>Step_</c>,
/// <c>Message_</c>, <c>Status_</c> and <c>Report*</c> entries of the UI resources (the same file, compiled into this
/// assembly), always read in the neutral (English) culture. An unknown code is shown with its arguments.
/// </summary>
public static class ReportTextFormatter
{
    private const int MaxPlaceholders = 4;

    private static readonly ResourceManager Manager =
        new("ServicesChecker.Mcp.Resources.ReportStrings", typeof(ReportTextFormatter).Assembly);

    public static bool HasText(string code) => Find("Message_" + code) is not null || Find("Step_" + code) is not null;

    public static string Operation(string operation) => Find("Operation_" + operation) ?? operation;

    public static string Status(OperationStatus status) => Find($"Status_{status}") ?? status.ToString();

    public static string Result(StepResult result) => Find($"StepResult_{result}") ?? result.ToString();

    public static string Message(OperationMessage message)
    {
        IReadOnlyList<string> arguments = message.Code == DeploymentCodes.RollbackFailed
            ? [string.Join(", ", message.Arguments)]
            : message.Arguments;

        return Format("Message_", message.Code, arguments);
    }

    /// <summary>A finished step with its recorded arguments.</summary>
    public static string Step(string code, IReadOnlyList<string> arguments)
    {
        // The process names are followed by the number of processes killed; only the names are shown.
        if (code == DeploymentCodes.StepKillProcesses && arguments.Count > 1)
            arguments = [string.Join(", ", arguments.Take(arguments.Count - 1))];

        return Format("Step_", code, arguments);
    }

    /// <summary>A step that starts or a file that was processed: the arguments known at that moment.</summary>
    public static string Progress(string code, IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0 && Find($"Step_{code}_started") is { } started)
            return started;

        // A restore does not know how many files there are.
        if (code == DeploymentCodes.ProgressFile && arguments.Count > 2 && arguments[2].Length == 0)
            return Format("Step_", "fileNoTotal", arguments);

        if (code == DeploymentCodes.StepKillProcesses)
            arguments = [string.Join(", ", arguments)];

        return Format("Step_", code, arguments);
    }

    /// <summary>The whole report: title with status, errors, warnings, steps, differing compared files and command output.</summary>
    public static string Report(OperationReport report)
    {
        var text = new StringBuilder();
        text.Append(Text("ReportTitle", Operation(report.Operation), report.Target))
            .Append(" - ")
            .AppendLine(Status(report.Status));

        AppendList(text, "ReportErrorsHeader", report.Errors.Select(Message));
        AppendList(text, "ReportWarningsHeader", report.Warnings.Select(Message));
        AppendList(text, "ReportStepsHeader", report.Steps.Select(s => Text(
            "ReportStepLine",
            Result(s.Result),
            Step(s.Code, s.Arguments),
            s.Duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture))));

        if (report.FileDifferences.Count > 0)
        {
            text.AppendLine().AppendLine(Text("ReportDifferencesHeader"));
            foreach (var difference in report.FileDifferences)
            {
                text.Append("- ").AppendLine(Text("ReportDifferenceHeader", difference.RelativePath, difference.PackagePath, difference.InstalledPath));
                if (difference.Binary)
                    text.Append("    ").AppendLine(Text("ReportDifferenceBinary"));
                foreach (var line in difference.DiffLines)
                    text.Append("    ").AppendLine(line);
                if (difference.Truncated)
                    text.Append("    ").AppendLine(Text("ReportDifferenceTruncated"));
            }
        }

        if (report.CommandOutput.Count > 0)
        {
            text.AppendLine().AppendLine(Text("ReportOutputHeader"));
            foreach (var line in report.CommandOutput)
                text.Append("    ").AppendLine(line);
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>A resource text in English; null when there is none.</summary>
    internal static string? Find(string name) => Manager.GetString(name, CultureInfo.InvariantCulture);

    /// <summary>A resource text formatted with the arguments; the name itself when the entry is missing.</summary>
    internal static string Text(string name, params object[] arguments)
    {
        var template = Find(name) ?? name;
        return arguments.Length == 0 ? template : string.Format(CultureInfo.InvariantCulture, template, arguments);
    }

    private static void AppendList(StringBuilder text, string header, IEnumerable<string> lines)
    {
        var items = lines.ToList();
        if (items.Count == 0)
            return;

        text.AppendLine().AppendLine(Text(header));
        foreach (var item in items)
            text.Append("- ").AppendLine(item);
    }

    private static string Format(string prefix, string code, IReadOnlyList<string> arguments)
    {
        var template = Find(prefix + code);
        if (template is null)
            return arguments.Count == 0 ? code : $"{code}: {string.Join(", ", arguments)}";

        // A step that has only started has fewer arguments than its text shows.
        var values = new object[Math.Max(MaxPlaceholders, arguments.Count)];
        for (var i = 0; i < values.Length; i++)
            values[i] = i < arguments.Count ? arguments[i] : string.Empty;

        return string.Format(CultureInfo.InvariantCulture, template, values).TrimEnd();
    }
}
