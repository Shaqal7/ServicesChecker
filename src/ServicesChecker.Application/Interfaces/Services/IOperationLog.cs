using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// The operation log <c>logs\operations-&lt;yyyyMMdd&gt;.log</c> next to the executable, written by the
/// GUI and the <c>--mcp</c> process. Files older than 14 days are removed on the first write of a day.
/// <para>
/// For readers: the entries of a day are in <c>operations-&lt;yyyyMMdd&gt;.log</c> and in its overflow files
/// <c>operations-&lt;yyyyMMdd&gt;-&lt;suffix&gt;.log</c>, created when a reader kept the daily file open
/// without allowing writes for longer than an append waits. Read every <c>operations-&lt;yyyyMMdd&gt;*.log</c>
/// of the day, and open the files with <c>FileShare.ReadWrite</c> so that appends are not pushed aside.
/// </para>
/// </summary>
public interface IOperationLog
{
    /// <summary>
    /// Appends the report. Never throws for a write failure and never changes the report: the failure is reported on
    /// standard error and in the trace only. There is no cancellation, so a cancelled operation is still logged.
    /// </summary>
    Task AppendAsync(OperationReport report);
}
