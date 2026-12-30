using System.Globalization;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Application.Formatting;

/// <summary>
/// Texts of operation reports: the codes and arguments of a report formatted with the <c>Operation_</c>,
/// <c>Status_</c>, <c>StepResult_</c>, <c>Step_</c> and <c>Message_</c> resource entries that
/// <paramref name="find"/> returns (null when there is none). The caller chooses the language.
/// </summary>
public sealed class OperationTextFormatter(Func<string, string?> find)
{
    private const int MaxPlaceholders = 4;

    public bool HasText(string code) => find("Message_" + code) is not null || find("Step_" + code) is not null;

    public string Operation(string operation) => find("Operation_" + operation) ?? operation;

    public string Status(OperationStatus status) => find($"Status_{status}") ?? status.ToString();

    public string Result(StepResult result) => find($"StepResult_{result}") ?? result.ToString();

    public string Message(OperationMessage message)
    {
        IReadOnlyList<string> arguments = message.Code == DeploymentCodes.RollbackFailed
            ? [string.Join(", ", message.Arguments)]
            : message.Arguments;

        return Format("Message_", message.Code, arguments);
    }

    /// <summary>A finished step of a report, with its recorded arguments.</summary>
    public string Step(string code, IReadOnlyList<string> arguments)
    {
        // The process names are followed by the number of processes killed; only the names are shown.
        if (code == DeploymentCodes.StepKillProcesses && arguments.Count > 1)
            arguments = [string.Join(", ", arguments.Take(arguments.Count - 1))];

        // The process names are followed by the numbers of processes closed and killed.
        if (code == DeploymentCodes.StepCloseProcesses && arguments.Count > 2)
            arguments = [string.Join(", ", arguments.SkipLast(2)), .. arguments.TakeLast(2)];

        return Format("Step_", code, arguments);
    }

    /// <summary>A step that starts or a file that was processed: the arguments known at that moment.</summary>
    public string Progress(string code, IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0 && find($"Step_{code}_started") is { } started)
            return started;

        // A restore does not know how many files there are.
        if (code == DeploymentCodes.ProgressFile && arguments.Count > 2 && arguments[2].Length == 0)
            return Format("Step_", "fileNoTotal", arguments);

        if (code == DeploymentCodes.StepKillProcesses)
            arguments = [string.Join(", ", arguments)];

        if (code == DeploymentCodes.StepCloseProcesses)
            return Format("Step_", code + "_started", [string.Join(", ", arguments)]);

        return Format("Step_", code, arguments);
    }

    private string Format(string prefix, string code, IReadOnlyList<string> arguments)
    {
        var template = find(prefix + code);
        if (template is null)
            return arguments.Count == 0 ? code : $"{code}: {string.Join(", ", arguments)}";

        // A step that has only started has fewer arguments than its text shows.
        var values = new object[Math.Max(MaxPlaceholders, arguments.Count)];
        for (var i = 0; i < values.Length; i++)
            values[i] = i < arguments.Count ? arguments[i] : string.Empty;

        // The arguments are strings already, so no culture changes them.
        return string.Format(CultureInfo.InvariantCulture, template, values).TrimEnd();
    }
}
