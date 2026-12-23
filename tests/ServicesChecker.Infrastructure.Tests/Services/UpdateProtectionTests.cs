using System.Reflection;
using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Services;

public class UpdateProtectionTests
{
    private const string AppDir = @"D:\Apps\AppA";
    private static readonly string ExePath = Path.Combine(AppDir, "ServicesChecker.exe");

    private static string BuildScript() => UpdateScriptBuilder.Build(
        AppDir,
        Path.Combine(AppDir, "_update_staging", "extracted"),
        Path.Combine(AppDir, "_update_staging"),
        Path.Combine(AppDir, "_update.log"),
        ExePath,
        4242);

    private static string RobocopyLine(string script) =>
        script.Split('\n').Single(l => l.TrimStart().StartsWith("robocopy ", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Script_ExcludesEveryProtectedFileName()
    {
        var robocopy = RobocopyLine(BuildScript());

        foreach (var name in ConfigurationFiles.ProtectedFileNames)
            robocopy.Should().Contain($"\"{name}\"", $"{name} is protected");
    }

    [Fact]
    public void Script_ExcludesLogsAndLocksOfThePackage()
    {
        var robocopy = RobocopyLine(BuildScript());

        // robocopy matches /XD against the source tree, so the excluded paths must be those of the staging folder.
        var staging = Path.Combine(AppDir, "_update_staging", "extracted");
        robocopy.Should().Contain("/XD").And.Contain($"\"{Path.Combine(staging, "logs")}\"")
            .And.Contain($"\"{Path.Combine(staging, "locks")}\"");
    }

    [Fact]
    public void Script_UsesShortRobocopyRetries()
    {
        RobocopyLine(BuildScript()).Should().Contain("/R:").And.Contain("/W:");
    }

    [Fact]
    public void Script_ChecksProcessesAgainBeforeCopying()
    {
        var script = BuildScript();

        var check = script.IndexOf("Get-Process", StringComparison.Ordinal);
        var copy = script.IndexOf("robocopy ", StringComparison.OrdinalIgnoreCase);

        check.Should().BeGreaterThan(0);
        check.Should().BeLessThan(copy);
        script.Should().Contain("Update aborted, no files were copied");
    }

    [Fact]
    public void ConfigurationFiles_EveryFileNameConstantIsEitherProtectedOrExplicitlyExempt()
    {
        // A new file-name constant must be added to ProtectedFileNames or to this list on purpose.
        string[] notProtected =
        [
            nameof(ConfigurationFiles.LogsDirectoryName),
            nameof(ConfigurationFiles.OperationLogFilePrefix),
            nameof(ConfigurationFiles.OperationLogFileExtension),
            nameof(ConfigurationFiles.LocksDirectoryName),
            nameof(ConfigurationFiles.DeployStateLockFileName),
            nameof(ConfigurationFiles.ProfileEnvironmentVariable)
        ];

        var constants = typeof(ConfigurationFiles)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
            .ToList();

        var unaccounted = constants
            .Where(f => !notProtected.Contains(f.Name))
            .Where(f => !ConfigurationFiles.ProtectedFileNames.Contains((string)f.GetRawConstantValue()!))
            .Select(f => f.Name);

        unaccounted.Should().BeEmpty();
    }

    [Fact]
    public void FindBlockingProcessIds_SecondProcessOfSameExe_Blocks()
    {
        var processes = new[] { new RunningProcess(100, "ServicesChecker", ExePath.ToUpperInvariant()) };

        UpdateProcessGuard.FindBlockingProcessIds(ExePath, 1, processes).Should().Equal(100);
    }

    [Fact]
    public void FindBlockingProcessIds_OwnProcess_IsIgnored()
    {
        var processes = new[] { new RunningProcess(1, "ServicesChecker", ExePath) };

        UpdateProcessGuard.FindBlockingProcessIds(ExePath, 1, processes).Should().BeEmpty();
    }

    [Fact]
    public void FindBlockingProcessIds_SameNameUnreadablePath_Blocks()
    {
        var processes = new[] { new RunningProcess(200, "ServicesChecker", null) };

        UpdateProcessGuard.FindBlockingProcessIds(ExePath, 1, processes).Should().Equal(200);
    }

    [Fact]
    public void FindBlockingProcessIds_SameNameOtherDirectory_DoesNotBlock()
    {
        var processes = new[] { new RunningProcess(300, "ServicesChecker", @"D:\Other\ServicesChecker.exe") };

        UpdateProcessGuard.FindBlockingProcessIds(ExePath, 1, processes).Should().BeEmpty();
    }

    [Fact]
    public void FindBlockingProcessIds_DifferentExecutableName_DoesNotBlock()
    {
        var processes = new[] { new RunningProcess(400, "OtherTool", null), new RunningProcess(401, "OtherTool", ExePath) };

        UpdateProcessGuard.FindBlockingProcessIds(ExePath, 1, processes).Should().BeEmpty();
    }

    [Fact]
    public void FindByName_UnknownProcessName_ReturnsEmpty()
    {
        RunningProcess.FindByName($"no-such-process-{Guid.NewGuid():N}").Should().BeEmpty();
    }

    [Fact]
    public void ApplyUpdateAndRestart_WithRunningSecondProcess_ReturnsBlockedWithPidAndCreatesNoScript()
    {
        using var app = new TempAppDirectory();
        var exe = Path.Combine(app.Path, "ServicesChecker.exe");
        var service = new TestableUpdateService(app, [new RunningProcess(777, "ServicesChecker", exe)]);

        var result = service.ApplyUpdateAndRestart(Path.Combine(app.Path, "_update_staging", "extracted"));

        result.IsBlocked.Should().BeTrue();
        result.BlockingProcessIds.Should().Equal(777);
        service.StartedScript.Should().BeNull();
        File.Exists(Path.Combine(app.Path, "_update_staging", "_update.cmd")).Should().BeFalse();
    }

    [Fact]
    public void ApplyUpdateAndRestart_WithUnreadableSameNameProcess_IsBlocked()
    {
        using var app = new TempAppDirectory();
        var service = new TestableUpdateService(app, [new RunningProcess(888, "ServicesChecker", null)]);

        var result = service.ApplyUpdateAndRestart(Path.Combine(app.Path, "_update_staging", "extracted"));

        result.BlockingProcessIds.Should().Equal(888);
        service.StartedScript.Should().BeNull();
    }

    [Fact]
    public void ApplyUpdateAndRestart_WithOnlyOtherExecutables_StartsGeneratedScript()
    {
        using var app = new TempAppDirectory();
        var service = new TestableUpdateService(app, [new RunningProcess(999, "OtherTool", null)]);
        var staging = Path.Combine(app.Path, "_update_staging", "extracted");
        Directory.CreateDirectory(staging); // the download step creates it before the update is applied

        var result = service.ApplyUpdateAndRestart(staging);

        result.IsBlocked.Should().BeFalse();
        service.StartedScript.Should().NotBeNull();
        var script = File.ReadAllText(service.StartedScript!);
        foreach (var name in ConfigurationFiles.ProtectedFileNames)
            script.Should().Contain($"\"{name}\"");
    }

    private sealed class TestableUpdateService(TempAppDirectory app, IReadOnlyList<RunningProcess> processes)
        : GitHubUpdateService(new HttpClient(), app.FileSystem)
    {
        public string? StartedScript { get; private set; }

        protected override IReadOnlyList<RunningProcess> GetRunningProcesses(string processName) => processes;

        protected override void StartScriptAndExit(string scriptPath) => StartedScript = scriptPath;
    }
}
