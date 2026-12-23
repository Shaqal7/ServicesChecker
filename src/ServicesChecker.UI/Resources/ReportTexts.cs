using ServicesChecker.Application.Formatting;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.UI.Resources;

/// <summary>
/// Texts of operation reports in the UI language: <see cref="OperationTextFormatter"/> over <see cref="Strings"/>,
/// without trailing white space.
/// </summary>
public static class ReportTexts
{
    private static readonly OperationTextFormatter Formatter = new(Strings.Find);

    public static bool HasText(string code) => Formatter.HasText(code);

    public static string Operation(string operation) => Formatter.Operation(operation);

    public static string Status(OperationStatus status) => Formatter.Status(status);

    public static string Result(StepResult result) => Formatter.Result(result);

    /// <summary>A running step or file: the arguments known at its start.</summary>
    public static string Progress(string code, IReadOnlyList<string> arguments) =>
        Formatter.Progress(code, arguments).TrimEnd();

    /// <summary>A finished step of a report, with its recorded arguments.</summary>
    public static string Step(string code, IReadOnlyList<string> arguments) => Formatter.Step(code, arguments).TrimEnd();

    public static string Message(OperationMessage message) => Formatter.Message(message).TrimEnd();
}
