using System.Text.Json;
using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Operations;

public class FileOperationLogTests : IDisposable
{
    private static readonly DateTimeOffset Today = new(2026, 12, 18, 9, 15, 0, TimeSpan.FromHours(1));

    private readonly TempAppDirectory _app = new();
    private readonly FixedTimeProvider _clock = new(Today);

    public void Dispose() => _app.Dispose();

    private string LogsDirectory => _app.File(ConfigurationFiles.LogsDirectoryName);

    private string LogFile(DateTimeOffset day) => Path.Combine(LogsDirectory, $"operations-{day:yyyyMMdd}.log");

    private static OperationReport SampleReport(string target = "App A") => new()
    {
        Operation = "deploy",
        Target = target,
        Status = OperationStatus.Warning,
        StartedAt = Today.AddMinutes(-2),
        FinishedAt = Today,
        Steps =
        [
            new OperationStep("stopServices", ["App A Service"], Today.AddMinutes(-2), TimeSpan.FromSeconds(3), StepResult.Success)
        ],
        FileDifferences = [new FileDifference("config/app.json", @"D:\Packages\appA\config\app.json", @"D:\Apps\AppA\config\app.json", ["- a", "+ b"], false)],
        CommandOutput = ["post deploy done"],
        Warnings = [new OperationMessage("serviceNotRunning", "App A Service")]
    };

    private static List<JsonElement> ReadEntries(string path) =>
        File.ReadAllLines(path)
            .Where(l => l.Length > 0)
            .Select(l => JsonDocument.Parse(l).RootElement.Clone())
            .ToList();

    /// <summary>Every entry of <paramref name="day"/>: the daily file and its overflow files.</summary>
    private List<string?> TargetsOfDay(DateTimeOffset day) =>
        Directory.GetFiles(LogsDirectory, $"operations-{day:yyyyMMdd}*.log")
            .SelectMany(ReadEntries)
            .Select(e => e.GetProperty("report").GetProperty("target").GetString())
            .ToList();

    [Fact]
    public async Task AppendAsync_WritesTheReportToTodaysFileWithATimestamp()
    {
        var log = new FileOperationLog(_app.FileSystem, _clock);

        await log.AppendAsync(SampleReport());

        var entry = ReadEntries(LogFile(Today)).Should().ContainSingle().Subject;
        DateTimeOffset.Parse(entry.GetProperty("loggedAt").GetString()!).Should().Be(Today);
        var report = entry.GetProperty("report");
        report.GetProperty("operation").GetString().Should().Be("deploy");
        report.GetProperty("target").GetString().Should().Be("App A");
        report.GetProperty("status").GetString().Should().Be("warning");
        report.GetProperty("steps")[0].GetProperty("code").GetString().Should().Be("stopServices");
        report.GetProperty("fileDifferences")[0].GetProperty("relativePath").GetString().Should().Be("config/app.json");
        report.GetProperty("commandOutput")[0].GetString().Should().Be("post deploy done");
        report.GetProperty("warnings")[0].GetProperty("code").GetString().Should().Be("serviceNotRunning");
    }

    [Fact]
    public async Task AppendAsync_TwoReports_AreTwoLinesInTheSameFile()
    {
        var log = new FileOperationLog(_app.FileSystem, _clock);

        await log.AppendAsync(SampleReport("App A"));
        await log.AppendAsync(SampleReport("App B"));

        ReadEntries(LogFile(Today)).Select(e => e.GetProperty("report").GetProperty("target").GetString())
            .Should().Equal("App A", "App B");
    }

    [Fact]
    public async Task AppendAsync_NextDay_WritesToANewFile()
    {
        var log = new FileOperationLog(_app.FileSystem, _clock);
        await log.AppendAsync(SampleReport("App A"));

        _clock.Now = Today.AddDays(1);
        await log.AppendAsync(SampleReport("App B"));

        ReadEntries(LogFile(Today)).Should().HaveCount(1);
        ReadEntries(LogFile(Today.AddDays(1)))[0].GetProperty("report").GetProperty("target").GetString().Should().Be("App B");
    }

    [Fact]
    public async Task AppendAsync_FirstWriteOfTheDay_DeletesLogsOlderThan14Days()
    {
        Directory.CreateDirectory(LogsDirectory);
        var kept = new[]
        {
            LogFile(Today.AddDays(-1)), LogFile(Today.AddDays(-14)),
            Path.Combine(LogsDirectory, $"operations-{Today.AddDays(-14):yyyyMMdd}-0123456789abcdef0123456789abcdef.log")
        };
        var deleted = new[]
        {
            LogFile(Today.AddDays(-15)), LogFile(Today.AddDays(-400)),
            Path.Combine(LogsDirectory, $"operations-{Today.AddDays(-15):yyyyMMdd}-0123456789abcdef0123456789abcdef.log")
        };
        var unrelated = new[]
        {
            Path.Combine(LogsDirectory, "operations-notadate.log"), Path.Combine(LogsDirectory, "other.log"),
            Path.Combine(LogsDirectory, $"operations-{Today.AddDays(-15):yyyyMMdd}x.log")
        };
        foreach (var file in kept.Concat(deleted).Concat(unrelated))
            File.WriteAllText(file, "{}\n");

        await new FileOperationLog(_app.FileSystem, _clock).AppendAsync(SampleReport());

        kept.Concat(unrelated).Should().OnlyContain(f => File.Exists(f));
        deleted.Should().OnlyContain(f => !File.Exists(f));
    }

    [Fact]
    public async Task AppendAsync_RetentionRunsAgainOnTheFirstWriteOfTheNextDay()
    {
        var log = new FileOperationLog(_app.FileSystem, _clock);
        await log.AppendAsync(SampleReport());
        var old = LogFile(Today.AddDays(-14));
        File.WriteAllText(old, "{}\n");

        await log.AppendAsync(SampleReport());
        File.Exists(old).Should().BeTrue("retention runs once a day");

        _clock.Now = Today.AddDays(1);
        await log.AppendAsync(SampleReport());
        File.Exists(old).Should().BeFalse();
    }

    [Fact]
    public async Task AppendAsync_WriteFails_DoesNotThrowAndDoesNotChangeTheReport()
    {
        // A directory with the name of today's log file makes opening the file fail.
        Directory.CreateDirectory(LogFile(Today));
        var report = SampleReport();
        var before = JsonSerializer.Serialize(report);

        var act = () => new FileOperationLog(_app.FileSystem, _clock).AppendAsync(report);

        await act.Should().NotThrowAsync();
        report.Status.Should().Be(OperationStatus.Warning);
        JsonSerializer.Serialize(report).Should().Be(before);
    }

    [Fact]
    public async Task AppendAsync_LogsDirectoryCannotBeCreated_DoesNotThrow()
    {
        _app.Write(ConfigurationFiles.LogsDirectoryName, "a file, not a directory");

        var act = () => new FileOperationLog(_app.FileSystem, _clock).AppendAsync(SampleReport());

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task AppendAsync_WhileAReaderHasTheFileOpen_Succeeds()
    {
        var log = new FileOperationLog(_app.FileSystem, _clock);
        await log.AppendAsync(SampleReport("App A"));

        using (new FileStream(LogFile(Today), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            await log.AppendAsync(SampleReport("App B"));

        ReadEntries(LogFile(Today)).Should().HaveCount(2);
    }

    [Fact]
    public async Task AppendAsync_WhileAReaderBlocksWriting_KeepsTheEntryInAnOverflowFileOfTheSameDay()
    {
        var log = new FileOperationLog(_app.FileSystem, _clock);
        await log.AppendAsync(SampleReport("App A"));

        // FileShare.Read is what File.ReadAllText, File.ReadAllLines and new StreamReader(path) use: it denies writers.
        using (new FileStream(LogFile(Today), FileMode.Open, FileAccess.Read, FileShare.Read))
            await log.AppendAsync(SampleReport("App B"));

        TargetsOfDay(Today).Should().BeEquivalentTo(["App A", "App B"]);
        Directory.GetFiles(LogsDirectory).Select(Path.GetFileName)
            .Should().ContainSingle(f => f != "operations-20261218.log")
            .Which.Should().MatchRegex(@"^operations-20261218-[0-9a-f]{32}\.log$");
    }

    [Fact]
    public async Task AppendAsync_WhileAReaderBlocksWriting_NextAppendAfterTheReaderGoesToTheDailyFile()
    {
        var log = new FileOperationLog(_app.FileSystem, _clock);
        await log.AppendAsync(SampleReport("App A"));
        using (new FileStream(LogFile(Today), FileMode.Open, FileAccess.Read, FileShare.Read))
            await log.AppendAsync(SampleReport("App B"));

        await log.AppendAsync(SampleReport("App C"));

        ReadEntries(LogFile(Today)).Select(e => e.GetProperty("report").GetProperty("target").GetString())
            .Should().Equal("App A", "App C");
        TargetsOfDay(Today).Should().BeEquivalentTo(["App A", "App B", "App C"]);
    }

    [Fact]
    public async Task AppendAsync_ParallelInOneProcess_KeepsEveryEntry()
    {
        var log = new FileOperationLog(_app.FileSystem, _clock);

        await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => log.AppendAsync(SampleReport($"item-{i}")))));

        ReadEntries(LogFile(Today)).Should().HaveCount(50);
    }

    [Fact]
    public async Task AppendAsync_TwoProcessesAppendingAtOnce_KeepEveryEntry()
    {
        const int perProcess = 300;
        // Each helper's log clock starts 2 minutes before midnight and moves 1 s per append, so both cross it.
        const string start = "2026-12-18T23:58:00Z";
        using var first = HelperProcess.Start("log-append", _app.Path, "first", perProcess.ToString(), start);
        using var second = HelperProcess.Start("log-append", _app.Path, "second", perProcess.ToString(), start);
        (await first.ReadLineAsync()).Should().Be("READY");
        (await second.ReadLineAsync()).Should().Be("READY");

        first.SendLine();
        second.SendLine();
        (await first.ReadLineAsync()).Should().Be("DONE");
        (await second.ReadLineAsync()).Should().Be("DONE");

        File.Exists(Path.Combine(LogsDirectory, "operations-20261218.log")).Should().BeTrue();
        File.Exists(Path.Combine(LogsDirectory, "operations-20261219.log")).Should().BeTrue();
        var targets = TargetsOfDay(DateTimeOffset.Parse(start)).Concat(TargetsOfDay(DateTimeOffset.Parse(start).AddDays(1))).ToList();
        targets.Should().HaveCount(2 * perProcess).And.OnlyHaveUniqueItems();
        targets.Should().Contain(["first-0", "first-299", "second-0", "second-299"]);
    }
}
