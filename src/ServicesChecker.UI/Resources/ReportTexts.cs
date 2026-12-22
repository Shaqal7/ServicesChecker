using System.Globalization;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.UI.Resources;

/// <summary>
/// Texts of operation reports: the codes and arguments of the report formatted with the <c>Operation_</c>,
/// <c>Step_</c> and <c>Message_</c> entries of the resources. An unknown code is shown as it is.
/// </summary>
public static class ReportTexts
{
    private const int MaxPlaceholders = 4;

    public static bool HasText(string code) =>
        Strings.Find("Message_" + code) is not null || Strings.Find("Step_" + code) is not null;

    public static string Operation(string operation) => Strings.Find("Operation_" + operation) ?? operation;

    public static string Status(OperationStatus status) => Strings.Find($"Status_{status}") ?? status.ToString();

    public static string Result(StepResult result) => Strings.Find($"StepResult_{result}") ?? result.ToString();

    /// <summary>A running step or file: the arguments known at its start.</summary>
    public static string Progress(string code, IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0 && Strings.Find($"Step_{code}_started") is { } started)
            return started;

        // A restore does not know how many files there are.
        if (code == DeploymentCodes.ProgressFile && arguments.Count > 2 && arguments[2].Length == 0)
            return Format("Step_", "fileNoTotal", arguments);

        if (code == DeploymentCodes.StepKillProcesses)
            arguments = [string.Join(", ", arguments)];

        return Format("Step_", code, arguments).TrimEnd();
    }

    /// <summary>A finished step of a report, with its recorded arguments.</summary>
    public static string Step(string code, IReadOnlyList<string> arguments)
    {
        // The process names are followed by the number of processes killed; only the names are shown.
        if (code == DeploymentCodes.StepKillProcesses && arguments.Count > 1)
            arguments = [string.Join(", ", arguments.Take(arguments.Count - 1))];

        return Format("Step_", code, arguments).TrimEnd();
    }

    public static string Message(OperationMessage message)
    {
        IReadOnlyList<string> arguments = message.Code == DeploymentCodes.RollbackFailed
            ? [string.Join(", ", message.Arguments)]
            : message.Arguments;

        return Format("Message_", message.Code, arguments).TrimEnd();
    }

    private static string Format(string prefix, string code, IReadOnlyList<string> arguments)
    {
        var template = Strings.Find(prefix + code);
        if (template is null)
            return arguments.Count == 0 ? code : $"{code}: {string.Join(", ", arguments)}";

        // A step that has only started has fewer arguments than its text shows.
        var values = new object[Math.Max(MaxPlaceholders, arguments.Count)];
        for (var i = 0; i < values.Length; i++)
            values[i] = i < arguments.Count ? arguments[i] : string.Empty;

        return string.Format(CultureInfo.CurrentCulture, template, values);
    }
}
