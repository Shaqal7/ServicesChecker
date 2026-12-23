using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Mcp.Tests.TestSupport;

/// <summary>An operation log that keeps the appended reports in memory.</summary>
internal sealed class RecordingOperationLog : IOperationLog
{
    private readonly List<OperationReport> _reports = [];

    public IReadOnlyList<OperationReport> Reports
    {
        get
        {
            lock (_reports)
                return [.. _reports];
        }
    }

    public Task AppendAsync(OperationReport report)
    {
        lock (_reports)
            _reports.Add(report);
        return Task.CompletedTask;
    }
}
