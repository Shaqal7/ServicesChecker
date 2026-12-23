using System.Globalization;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

/// <summary>An operation report as texts for the report panel.</summary>
public sealed class ReportViewModel
{
    public ReportViewModel(OperationReport report)
    {
        Title = string.Format(CultureInfo.CurrentCulture, Strings.ReportTitle,
            ReportTexts.Operation(report.Operation), report.Target);
        StatusText = ReportTexts.Status(report.Status);
        IsSuccess = report.Status is OperationStatus.Success or OperationStatus.NoChange;
        IsWarning = report.Status == OperationStatus.Warning;
        IsFailed = report.Status is OperationStatus.Failed or OperationStatus.RolledBack;
        Errors = report.Errors.Select(ReportTexts.Message).ToList();
        Warnings = report.Warnings.Select(ReportTexts.Message).ToList();
        Steps = report.Steps.Select(step => string.Format(CultureInfo.CurrentCulture, Strings.ReportStepLine,
            ReportTexts.Result(step.Result),
            ReportTexts.Step(step.Code, step.Arguments),
            // The interface is English only, so the number follows it and not the system's regional settings.
            step.Duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture))).ToList();
        Differences = report.FileDifferences.Select(Describe).ToList();
        CommandOutput = string.Join(Environment.NewLine, report.CommandOutput);
    }

    public string Title { get; }
    public string StatusText { get; }
    public bool IsSuccess { get; }
    public bool IsWarning { get; }
    public bool IsFailed { get; }
    public IReadOnlyList<string> Errors { get; }
    public IReadOnlyList<string> Warnings { get; }
    public IReadOnlyList<string> Steps { get; }
    public IReadOnlyList<FileDifferenceViewModel> Differences { get; }
    public string CommandOutput { get; }

    public bool HasErrors => Errors.Count > 0;
    public bool HasWarnings => Warnings.Count > 0;
    public bool HasSteps => Steps.Count > 0;
    public bool HasDifferences => Differences.Count > 0;
    public bool HasCommandOutput => CommandOutput.Length > 0;

    private static FileDifferenceViewModel Describe(FileDifference difference)
    {
        var lines = difference.Binary ? [Strings.ReportDifferenceBinary] : difference.DiffLines.ToList();
        if (difference.Truncated)
            lines.Add(Strings.ReportDifferenceTruncated);

        return new FileDifferenceViewModel(
            string.Format(CultureInfo.CurrentCulture, Strings.ReportDifferenceHeader,
                difference.RelativePath, difference.PackagePath, difference.InstalledPath),
            string.Join(Environment.NewLine, lines));
    }
}

public sealed record FileDifferenceViewModel(string Header, string Text);
