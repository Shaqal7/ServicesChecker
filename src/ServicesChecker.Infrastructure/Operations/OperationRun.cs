using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>The report of one deployment or fetch operation with its open step and progress reporting.</summary>
internal class OperationRun
{
    private readonly IProgress<OperationProgress>? _progress;
    private readonly TimeProvider _timeProvider;
    private string? _stepCode;
    private IReadOnlyList<string> _stepArguments = [];
    private DateTimeOffset _stepStartedAt;

    public OperationRun(string operation, string target, IProgress<OperationProgress>? progress, TimeProvider timeProvider)
    {
        _progress = progress;
        _timeProvider = timeProvider;
        Report = new OperationReport { Operation = operation, Target = target, StartedAt = timeProvider.GetLocalNow() };
    }

    public OperationReport Report { get; }

    public void SetTarget(string target) => Report.Target = target;

    /// <summary>Closes the open step (as a success) and opens a new one, reporting it as progress.</summary>
    public void Begin(string code, params string[] arguments)
    {
        Finish(StepResult.Success);
        _stepCode = code;
        _stepArguments = arguments;
        _stepStartedAt = _timeProvider.GetLocalNow();
        Progress(code, arguments);
    }

    /// <summary>Closes the open step, optionally replacing its arguments with what the step found.</summary>
    public void Finish(StepResult result, params string[] arguments)
    {
        if (_stepCode is null)
            return;
        var now = _timeProvider.GetLocalNow();
        Report.Steps.Add(new OperationStep(
            _stepCode, arguments.Length > 0 ? arguments : _stepArguments, _stepStartedAt, now - _stepStartedAt, result));
        _stepCode = null;
    }

    public void Progress(string code, params string[] arguments) =>
        _progress?.Report(new OperationProgress(Report.Target, code, arguments));

    public void Fail(string code, params string[] arguments) => Fail(new OperationMessage(code, arguments));

    public void Fail(OperationMessage error) => Fail([error]);

    public void Fail(IEnumerable<OperationMessage> errors)
    {
        Finish(StepResult.Failed);
        Report.Errors.AddRange(errors);
        Report.Status = OperationStatus.Failed;
    }

    /// <summary>Adds a warning; a successful operation becomes <see cref="OperationStatus.Warning"/>.</summary>
    public void Warn(OperationMessage warning)
    {
        AddWarnings([warning]);
        if (Report.Status == OperationStatus.Success)
            Report.Status = OperationStatus.Warning;
    }

    public void Warn(string code, params string[] arguments) => Warn(new OperationMessage(code, arguments));

    /// <summary>Adds warnings that do not change the status (e.g. a state file read with a warning).</summary>
    public void AddWarnings(IEnumerable<OperationMessage> warnings)
    {
        foreach (var warning in warnings)
        {
            if (!Report.Warnings.Contains(warning))
                Report.Warnings.Add(warning);
        }
    }

    /// <summary>Takes over steps, messages, differences and output of a part of this operation (the fetch of "update").</summary>
    public void Include(OperationReport part)
    {
        Finish(StepResult.Success);
        Report.Steps.AddRange(part.Steps);
        Report.Errors.AddRange(part.Errors);
        AddWarnings(part.Warnings);
        Report.FileDifferences.AddRange(part.FileDifferences);
        Report.CommandOutput.AddRange(part.CommandOutput);
    }
}
