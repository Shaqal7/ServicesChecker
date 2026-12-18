using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// Daily operation log <c>logs\operations-&lt;yyyyMMdd&gt;.log</c> next to the executable, one JSON object
/// per line (<c>loggedAt</c>, <c>report</c>). An append opens the file for writing with
/// <see cref="FileShare.Read"/>: readers are allowed, a second writer (the other process) gets a sharing
/// violation and retries, so appends from the GUI and the <c>--mcp</c> process never overwrite each other.
/// Nothing is written to standard output.
/// </summary>
public sealed class FileOperationLog : IOperationLog
{
    private const int RetentionDays = 14;
    private const int MaxAttempts = 40;
    private const string DateFormat = "yyyyMMdd";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IFileSystemService _fileSystem;
    private readonly TimeProvider _timeProvider;

    // Appends of this process queue here; the file share mode orders them against other processes.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateOnly? _retentionDoneFor;

    public FileOperationLog(IFileSystemService fileSystem, TimeProvider timeProvider)
    {
        _fileSystem = fileSystem;
        _timeProvider = timeProvider;
    }

    public async Task AppendAsync(OperationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        await _gate.WaitAsync();
        try
        {
            var now = _timeProvider.GetLocalNow();
            var day = DateOnly.FromDateTime(now.DateTime);
            var directory = Path.Combine(_fileSystem.GetAppDirectory(), ConfigurationFiles.LogsDirectoryName);
            Directory.CreateDirectory(directory);

            if (_retentionDoneFor != day)
            {
                DeleteOldLogs(directory, day);
                _retentionDoneFor = day;
            }

            var line = JsonSerializer.Serialize(new LogEntry(now, report), OperationJson.Compact) + Environment.NewLine;
            await AppendWithRetryAsync(Path.Combine(directory, FileName(day)), Utf8NoBom.GetBytes(line));
        }
        catch (Exception ex)
        {
            ReportFailure(ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string FileName(DateOnly day) =>
        ConfigurationFiles.OperationLogFilePrefix + day.ToString(DateFormat, CultureInfo.InvariantCulture) + ConfigurationFiles.OperationLogFileExtension;

    private static async Task AppendWithRetryAsync(string path, byte[] bytes)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                await stream.WriteAsync(bytes);
                return;
            }
            catch (IOException ex) when (LockFile.IsSharingViolation(ex) && attempt < MaxAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 30)));
            }
        }
    }

    /// <summary>Deletes logs whose date in the file name is more than 14 days before <paramref name="today"/>.</summary>
    private static void DeleteOldLogs(string directory, DateOnly today)
    {
        var oldest = today.AddDays(-RetentionDays);
        var pattern = ConfigurationFiles.OperationLogFilePrefix + "*" + ConfigurationFiles.OperationLogFileExtension;
        foreach (var file in Directory.EnumerateFiles(directory, pattern))
        {
            var name = Path.GetFileNameWithoutExtension(file)[ConfigurationFiles.OperationLogFilePrefix.Length..];
            if (!DateOnly.TryParseExact(name, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date >= oldest)
                continue;

            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ReportFailure(ex);
            }
        }
    }

    private static void ReportFailure(Exception exception)
    {
        var message = $"ServicesChecker: operation log not written: {exception.GetType().Name}: {exception.Message}";
        Trace.TraceWarning(message);
        try
        {
            Console.Error.WriteLine(message);
        }
        catch (IOException)
        {
            // No usable standard error: the trace is all there is.
        }
    }

    private sealed record LogEntry(DateTimeOffset LoggedAt, OperationReport Report);
}
