using System.Globalization;
using System.Resources;
using System.Text;
using ServicesChecker.Application.Formatting;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Mcp.Formatting;

/// <summary>
/// English texts of operation reports for MCP tool results. The texts are the <c>Operation_</c>, <c>Step_</c>,
/// <c>Message_</c>, <c>Status_</c> and <c>Report*</c> entries of the UI resources (the same file, compiled into this
/// assembly), always read in the neutral (English) culture. An unknown code is shown with its arguments.
/// Arguments, names, paths, file content and command output go through <see cref="DisplayText.Escape"/>, so a value
/// cannot break out of its line.
/// </summary>
public static class ReportTextFormatter
{
    private static readonly ResourceManager Manager =
        new("ServicesChecker.Mcp.Resources.ReportStrings", typeof(ReportTextFormatter).Assembly);

    private static readonly OperationTextFormatter Formatter = new(Find);

    public static bool HasText(string code) => Formatter.HasText(code);

    public static string Operation(string operation) => Formatter.Operation(operation);

    public static string Status(OperationStatus status) => Formatter.Status(status);

    public static string Result(StepResult result) => Formatter.Result(result);

    public static string Message(OperationMessage message) => DisplayText.Escape(Formatter.Message(message));

    /// <summary>A finished step with its recorded arguments.</summary>
    public static string Step(string code, IReadOnlyList<string> arguments) =>
        DisplayText.Escape(Formatter.Step(code, arguments));

    /// <summary>A step that starts or a file that was processed: the arguments known at that moment.</summary>
    public static string Progress(string code, IReadOnlyList<string> arguments) =>
        DisplayText.Escape(Formatter.Progress(code, arguments));

    /// <summary>The whole report: title with status, errors, warnings, steps, differing compared files and command output.</summary>
    public static string Report(OperationReport report)
    {
        var text = new StringBuilder();
        text.Append(DisplayText.Escape(Text("ReportTitle", Operation(report.Operation), report.Target)))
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
                text.Append("- ").AppendLine(DisplayText.Escape(
                    Text("ReportDifferenceHeader", difference.RelativePath, difference.PackagePath, difference.InstalledPath)));
                if (difference.Binary)
                    text.Append("    ").AppendLine(Text("ReportDifferenceBinary"));
                foreach (var line in difference.DiffLines)
                    text.Append("    ").AppendLine(DisplayText.Escape(line, keepTabs: true));
                if (difference.Truncated)
                    text.Append("    ").AppendLine(Text("ReportDifferenceTruncated"));
            }
        }

        if (report.CommandOutput.Count > 0)
        {
            text.AppendLine().AppendLine(Text("ReportOutputHeader"));
            foreach (var line in report.CommandOutput)
                text.Append("    ").AppendLine(DisplayText.Escape(line, keepTabs: true));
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
            text.Append("- ").AppendLine(DisplayText.Escape(item));
    }
}
