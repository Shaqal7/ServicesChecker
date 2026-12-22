using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.DependencyInjection;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Mcp.Tests.Integration;

/// <summary>
/// Scenarios of the SC-1 plan on a real <c>ServicesChecker.exe --mcp</c> process. "The GUI side" is the
/// application's own service registration in this test process, pointed at the same application directory:
/// a second process sharing the lock files and the deploy state.
/// </summary>
public class McpScenarioTests : IDisposable
{
    private const string Variable = "SERVICESCHECKER_PROFILE";

    private readonly McpApplication _app = new();
    private readonly List<ServiceProvider> _providers = [];

    public void Dispose()
    {
        foreach (var provider in _providers)
            provider.Dispose();
        _app.Dispose();
    }

    [Fact]
    public async Task S1_ProfileFromTheVariable_GetStatusMergesProfileAndLocalItemsWithOrigin()
    {
        var profile = WriteProfile("team.json", "Team");
        _app.WriteConfig("services.json", new[] { new { name = "Local Svc Missing", type = 0 } });
        _app.WriteConfig("logfiles.json", new[] { new { filePath = _app.Folder("logs") + @"\local.log", fileName = "local.log" } });
        _app.WriteConfig("packages.json", new
        {
            packageSources = new[] { Source("Local Source") },
            deployments = new[] { Deployment("Local Deployment", "Team Source") }
        });

        var status = await StatusAsync(new Dictionary<string, string> { [Variable] = profile });

        var lines = status.Split('\n');
        lines.Should().Contain(l => l.Contains(profile) && l.Contains("environment variable"));
        lines.Should().Contain(l => l.StartsWith("- Team Svc Missing [Profile]"));
        lines.Should().Contain(l => l.StartsWith("- Local Svc Missing [Local]"));
        lines.Should().Contain(l => l.StartsWith("- Team Source [Profile]"));
        lines.Should().Contain(l => l.StartsWith("- Local Source [Local]"));
        lines.Should().Contain(l => l.StartsWith("- Team Deployment [Profile]"));
        lines.Should().Contain(l => l.StartsWith("- Local Deployment [Local]"));
        lines.Should().Contain(l => l.StartsWith("- Team.log [Profile]: ") && l.Contains("Team.log"));
        lines.Should().Contain(l => l.StartsWith("- local.log [Local]: "));
    }

    [Fact]
    public async Task S2_FieldAndVariableBothSet_GetStatusUsesTheVariable()
    {
        var fromField = WriteProfile("field.json", "Field");
        var fromVariable = WriteProfile("variable.json", "Variable");
        _app.WriteConfig("settings.json", new { profilePath = fromField });

        var status = await StatusAsync(new Dictionary<string, string> { [Variable] = fromVariable });

        status.Should().Contain("Variable Svc Missing").And.Contain(fromVariable);
        status.Should().NotContain("Field Svc Missing").And.NotContain(fromField);
    }

    [Fact]
    public async Task S3_ProfileBecomesUnreachable_TheCopyIsUsed_AndWithoutACopyOnlyTheLocalItems()
    {
        var profile = WriteProfile("team.json", "Team");
        _app.WriteConfig("settings.json", new { profilePath = profile });
        _app.WriteConfig("services.json", new[] { new { name = "Local Svc Missing", type = 0 } });
        using var session = _app.StartSession();
        await session.InitializeAsync();
        (await session.CallToolAsync("get_status")).Text.Should().Contain("Profile loaded from");

        File.Delete(profile);
        var cached = await session.CallToolAsync("get_status");
        File.Delete(Path.Combine(_app.AppDirectory, "profile-cache.json"));
        var unavailable = await session.CallToolAsync("get_status");

        cached.Text.Should().Contain("Using the copy saved on 20").And.Contain("Team Svc Missing [Profile]")
            .And.Contain("Local Svc Missing [Local]");
        unavailable.Text.Should().Contain("Profile unavailable:").And.Contain("Only the local configuration is used.")
            .And.Contain("Local Svc Missing [Local]").And.NotContain("Team Svc Missing");
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("""{ "schemaVersion": 99, "services": [ { "name": "Future Svc" } ] }""")]
    public async Task S4_BrokenOrNewerProfile_IsTreatedAsUnavailableAndDoesNotOverwriteTheCopy(string badProfile)
    {
        var profile = WriteProfile("team.json", "Team");
        _app.WriteConfig("settings.json", new { profilePath = profile });
        using var session = _app.StartSession();
        await session.InitializeAsync();
        await session.CallToolAsync("get_status");
        var cachePath = Path.Combine(_app.AppDirectory, "profile-cache.json");
        var cacheBefore = File.ReadAllBytes(cachePath);

        File.WriteAllText(profile, badProfile);
        var status = await session.CallToolAsync("get_status");

        status.Text.Should().Contain("Using the copy saved on").And.Contain("Team Svc Missing [Profile]")
            .And.NotContain("Future Svc");
        File.ReadAllBytes(cachePath).Should().Equal(cacheBefore);
    }

    [Fact]
    public async Task S5_InvalidAndDuplicateEntries_AreRejectedWithAReason_AndTheRestWorks()
    {
        var profile = Path.Combine(_app.Folder("profile"), "team.json");
        File.WriteAllText(profile, JsonSerializer.Serialize(new
        {
            services = new[] { new { name = "Good Svc Missing" }, new { name = "" }, new { name = "Good Svc Missing" } }
        }));
        _app.WriteConfig("settings.json", new { profilePath = profile, packagesRoot = _app.Folder("work") });
        _app.WriteConfig("packages.json", new
        {
            packageSources = new[] { Source("Good Source"), new { name = "No Pick", source = @"C:\builds" } }
        });

        var status = await StatusAsync();

        status.Should().Contain("Services (1):").And.Contain("Package sources (1):").And.Contain("- Good Source [Local]");
        status.Should().Contain("Rejected configuration entries (3):");
        var rejected = status[status.IndexOf("Rejected configuration entries", StringComparison.Ordinal)..]
            .Split('\n').Skip(1).ToList();
        rejected.Should().Contain(l => l.Contains("team.json") && l.Contains("Good Svc Missing"));
        rejected.Should().Contain(l => l.Contains("packages.json") && l.Contains("No Pick") && l.Contains("pick"));
    }

    [Fact]
    public async Task S15_DeploymentStoppingAServiceThatDoesNotExist_FailsBeforeAnyChange()
    {
        // The real Windows service manager: it only looks the name up.
        var missing = $"sc-missing-{Guid.NewGuid():N}";
        var (_, installDir) = Configure(stopServices: [missing], postDeploy: null);
        File.WriteAllText(Path.Combine(installDir, "AppA.dll"), "installed");
        using var session = _app.StartSession();
        await session.InitializeAsync();
        await session.CallToolAsync("fetch_packages");

        var deploy = await session.CallToolAsync("deploy", new JsonObject { ["name"] = "App A" });

        deploy.IsError.Should().BeTrue(deploy.Text);
        deploy.Text.Should().Contain("Deploy: App A - Failed").And.Contain(missing);
        File.ReadAllText(Path.Combine(installDir, "AppA.dll")).Should().Be("installed");
        Directory.Exists(Path.Combine(_app.Root.Path, "packages", "_backups")).Should().BeFalse();
    }

    [Fact]
    public async Task S27_McpDeploymentRunning_TheGuiSideIsRefused_AndRunsAfterItEnded()
    {
        var marker = Path.Combine(_app.Folder("markers"), "postdeploy");
        Configure(stopServices: [], postDeploy: $"sleep \"{_app.AppDirectory}\" 5000 \"{marker}\"");
        using var session = _app.StartSession();
        await session.InitializeAsync();
        (await session.CallToolAsync("fetch_packages")).IsError.Should().BeFalse();
        var gui = GuiSide();

        var running = session.SendToolCall("deploy", new JsonObject { ["name"] = "App A" });
        await WaitForFileAsync(marker + ".started");
        var refused = await gui.DeployAsync("App A", force: true);
        var first = ToolCallResult.From(await session.WaitForResponseAsync(running));
        var after = await gui.DeployAsync("App A", force: true);

        refused.Status.Should().Be(OperationStatus.Failed);
        refused.Errors.Should().Contain(e => e.Code == OperationCodes.OperationInProgress);
        first.IsError.Should().BeFalse(first.Text);
        after.Status.Should().Be(OperationStatus.Success);
    }

    [Fact]
    public async Task S27_GuiSideDeploymentRunning_TheMcpCallIsRefusedAsOperationInProgress()
    {
        var marker = Path.Combine(_app.Folder("markers"), "postdeploy");
        Configure(stopServices: [], postDeploy: $"sleep \"{_app.AppDirectory}\" 5000 \"{marker}\"");
        using var session = _app.StartSession();
        await session.InitializeAsync();
        (await session.CallToolAsync("fetch_packages")).IsError.Should().BeFalse();

        var running = Task.Run(() => GuiSide().DeployAsync("App A"));
        await WaitForFileAsync(marker + ".started");
        var refused = await session.CallToolAsync("deploy", new JsonObject { ["name"] = "App A" });
        var first = await running;

        refused.IsError.Should().BeTrue(refused.Text);
        refused.Text.Should().Contain("in progress");
        first.Status.Should().Be(OperationStatus.Success);
    }

    [Fact]
    public async Task S27_McpProcessKilledDuringADeployment_TheLockIsFree()
    {
        var marker = Path.Combine(_app.Folder("markers"), "postdeploy");
        Configure(stopServices: [], postDeploy: $"sleep \"{_app.AppDirectory}\" 5000 \"{marker}\"");
        var session = _app.StartSession();
        try
        {
            await session.InitializeAsync();
            (await session.CallToolAsync("fetch_packages")).IsError.Should().BeFalse();
            session.SendToolCall("deploy", new JsonObject { ["name"] = "App A" });
            await WaitForFileAsync(marker + ".started");
        }
        finally
        {
            // Kills the server and its post-deploy command, the way a crash would.
            session.Dispose();
        }

        var after = await GuiSide().DeployAsync("App A", force: true);

        after.Errors.Should().NotContain(e => e.Code == OperationCodes.OperationInProgress);
        after.Status.Should().Be(OperationStatus.Success);
    }

    [Fact]
    public async Task S32_UpdateWhileAnMcpServerRuns_IsBlockedWithItsProcessIdAndNoScriptIsWritten()
    {
        using var session = _app.StartSession();
        await session.InitializeAsync();
        var updater = new NeverStartingUpdateService(FileSystem());

        var result = updater.ApplyUpdateAndRestart(_app.Folder(@"app\_update_staging\extracted"));

        result.IsBlocked.Should().BeTrue();
        result.BlockingProcessIds.Should().Contain(session.ProcessId);
        File.Exists(Path.Combine(_app.AppDirectory, "_update_staging", "_update.cmd")).Should().BeFalse();
    }

    private async Task<string> StatusAsync(IReadOnlyDictionary<string, string>? environment = null)
    {
        using var session = _app.StartSession(environment);
        await session.InitializeAsync();
        var status = await session.CallToolAsync("get_status");
        status.IsError.Should().BeFalse(status.Text);
        session.InvalidLines.Should().BeEmpty();
        return status.Text.ReplaceLineEndings("\n");
    }

    private string WriteProfile(string fileName, string prefix)
    {
        var path = Path.Combine(_app.Folder("profile"), fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            services = new[] { new { name = prefix + " Svc Missing" } },
            logFiles = new[] { new { filePath = Path.Combine(_app.Folder("logs"), prefix + ".log") } },
            packageSources = new[] { Source(prefix + " Source") },
            deployments = new[] { Deployment(prefix + " Deployment", prefix + " Source") }
        }));
        return path;
    }

    private object Source(string name) => new
    {
        name,
        source = _app.Folder("builds"),
        pick = "newestFolder",
        action = "copy",
        target = name.Replace(" ", string.Empty)
    };

    private object Deployment(string name, string from) => new { name, from, installDir = _app.Folder("install") };

    private (string PackagesRoot, string InstallDir) Configure(string[] stopServices, string? postDeploy)
    {
        var builds = _app.Folder(@"builds\appA");
        var version = Directory.CreateDirectory(Path.Combine(builds, "1.0.0")).FullName;
        File.WriteAllText(Path.Combine(version, "AppA.dll"), "version 1");
        var packagesRoot = _app.Folder("packages");
        var installDir = _app.Folder(@"install\appA");

        _app.WriteConfig("settings.json", new { packagesRoot });
        _app.WriteConfig("packages.json", new
        {
            packageSources = new[] { new { name = "App A", source = builds, pick = "newestFolder", action = "copy", target = "AppA" } },
            deployments = new[]
            {
                new
                {
                    name = "App A",
                    from = "App A",
                    installDir,
                    stopServices,
                    postDeploy = postDeploy is null
                        ? null
                        : new { command = McpApplication.HelperExecutablePath, args = postDeploy, timeoutSeconds = 120 }
                }
            }
        });
        return (packagesRoot, installDir);
    }

    private IFileSystemService FileSystem()
    {
        var real = new FileSystemService();
        var fileSystem = new Mock<IFileSystemService>();
        fileSystem.Setup(x => x.GetAppDirectory()).Returns(_app.AppDirectory);
        fileSystem.Setup(x => x.FileExists(It.IsAny<string>())).Returns<string>(real.FileExists);
        fileSystem.Setup(x => x.GetFileSize(It.IsAny<string>())).Returns<string>(real.GetFileSize);
        fileSystem.Setup(x => x.GetLastModified(It.IsAny<string>())).Returns<string>(real.GetLastModified);
        fileSystem.Setup(x => x.ReadAllTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>(real.ReadAllTextAsync);
        fileSystem.Setup(x => x.WriteAllTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(real.WriteAllTextAsync);
        return fileSystem.Object;
    }

    private IDeploymentService GuiSide()
    {
        var environment = new Mock<IEnvironmentVariables>();
        var services = new ServiceCollection().AddInfrastructure();
        services.Replace(ServiceDescriptor.Singleton(FileSystem()));
        services.Replace(ServiceDescriptor.Singleton(environment.Object));
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return provider.GetRequiredService<IDeploymentService>();
    }

    private static async Task WaitForFileAsync(string path)
    {
        var until = DateTime.UtcNow.AddSeconds(60);
        while (!File.Exists(path))
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException($"{path} did not appear");
            await Task.Delay(50);
        }
    }

    /// <summary>The updater with the real process list; starting the script (which ends the process) is a failure.</summary>
    private sealed class NeverStartingUpdateService(IFileSystemService fileSystem)
        : GitHubUpdateService(new HttpClient(), fileSystem)
    {
        protected override void StartScriptAndExit(string scriptPath) =>
            throw new InvalidOperationException("the update must be blocked");
    }
}
