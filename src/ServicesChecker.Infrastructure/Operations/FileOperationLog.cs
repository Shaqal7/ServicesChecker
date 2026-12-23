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
/// A reader that denies writing (any open with <see cref="FileShare.Read"/>, which is what
/// <c>File.ReadAllText</c> and <c>new StreamReader(path)</c> use) and keeps the file open longer than the
/// retries makes the append write the entry to a new overflow file of the same day,
/// <c>operations-&lt;yyyyMMdd&gt;-&lt;32 hex digits&gt;.log</c>, instead of losing it.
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
            await AppendWithRetryAsync(directory, day, Utf8NoBom.GetBytes(line));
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

    private static string OverflowFileName(DateOnly day) =>
        ConfigurationFiles.OperationLogFilePrefix + day.ToString(DateFormat, CultureInfo.InvariantCulture) + "-"
        + Guid.NewGuid().ToString("N") + ConfigurationFiles.OperationLogFileExtension;

    private static async Task AppendWithRetryAsync(string directory, DateOnly day, byte[] bytes)
    {
        var path = Path.Combine(directory, FileName(day));
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                await stream.WriteAsync(bytes);
                return;
            }
            catch (IOException ex) when (LockFile.IsSharingViolation(ex))
            {
                if (attempt >= MaxAttempts)
                    break;
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 30)));
            }
        }

        // Still held: a reader that denies writing keeps the file open. A new file of the same day keeps the entry.
        await using var overflow = new FileStream(
            Path.Combine(directory, OverflowFileName(day)), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        await overflow.WriteAsync(bytes);
    }

    /// <summary>
    /// Deletes daily and overflow logs whose date in the file name is more than 14 days before <paramref name="today"/>.
    /// </summary>
    private static void DeleteOldLogs(string directory, DateOnly today)
    {
        var oldest = today.AddDays(-RetentionDays);
        var pattern = ConfigurationFiles.OperationLogFilePrefix + "*" + ConfigurationFiles.OperationLogFileExtension;
        foreach (var file in Directory.EnumerateFiles(directory, pattern))
        {
            if (!TryGetDate(Path.GetFileNameWithoutExtension(file), out var date) || date >= oldest)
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

    /// <summary>The date of <c>operations-&lt;yyyyMMdd&gt;</c> or <c>operations-&lt;yyyyMMdd&gt;-&lt;suffix&gt;</c>.</summary>
    private static bool TryGetDate(string fileNameWithoutExtension, out DateOnly date)
    {
        date = default;
        var name = fileNameWithoutExtension[ConfigurationFiles.OperationLogFilePrefix.Length..];
        if (name.Length > DateFormat.Length && name[DateFormat.Length] != '-')
            return false;

        var datePart = name.Length > DateFormat.Length ? name[..DateFormat.Length] : name;
        return DateOnly.TryParseExact(datePart, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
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
