using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using ModelContextProtocol.Client;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Mcp.Tests.Integration;

/// <summary>
/// End-to-end tests on the built <c>ServicesChecker.exe</c> (a WinExe) started with <c>--mcp</c> and redirected
/// standard handles, the way an MCP client starts it. No GUI runs: every test starts the server process on its own.
/// Windows services are not created here (that needs rights the tests do not have); the configured service names
/// do not exist on the machine.
/// </summary>
public class McpExecutableTests : IDisposable
{
    private static readonly string[] ToolNames =
        ["get_status", "start_service", "stop_service", "fetch_packages", "deploy", "update", "rollback"];

    private readonly McpApplication _app = new();

    public void Dispose() => _app.Dispose();

    /// <summary>A package source with one version folder and a deployment of it with the given post-deploy command arguments.</summary>
    private (string PackagesRoot, string InstallDir) ConfigurePackage(string postDeployArguments)
    {
        var builds = _app.Folder(@"builds\appA");
        var version = Directory.CreateDirectory(Path.Combine(builds, "1.0.0")).FullName;
        File.WriteAllText(Path.Combine(version, "AppA.dll"), "version 1");
        File.WriteAllText(Path.Combine(version, "readme.txt"), "read me");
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
                    postDeploy = new { command = McpApplication.HelperExecutablePath, args = postDeployArguments, timeoutSeconds = 120 }
                }
            }
        });
        return (packagesRoot, installDir);
    }

    [Fact]
    public async Task S28_SessionWithMcpClient_ListsSevenToolsWithDescriptionsAndAnnotations()
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "servicechecker",
            Command = _app.ExecutablePath,
            Arguments = ["--mcp"],
            WorkingDirectory = _app.Root.Path
        });
        await using var client = await McpClient.CreateAsync(transport).WaitAsync(TimeSpan.FromSeconds(60));

        var tools = await client.ListToolsAsync();

        client.ServerInfo!.Name.Should().Be("servicechecker");
        client.ServerInfo!.Version.Should().NotBeNullOrWhiteSpace();
        tools.Select(t => t.Name).Should().BeEquivalentTo(ToolNames);
        tools.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.Description));
        tools.Single(t => t.Name == "get_status").ProtocolTool.Annotations!.ReadOnlyHint.Should().BeTrue();
        tools.Where(t => t.Name != "get_status").Should().OnlyContain(t => t.ProtocolTool.Annotations!.DestructiveHint == true);
    }

    [Fact]
    public async Task S28_S29_SessionWithoutGui_StdoutCarriesOnlyJsonRpc_AndUnknownNameIsAToolErrorWithTheAvailableNames()
    {
        ConfigurePackage("exit x 0");
        using var session = _app.StartSession();

        var initialize = await session.InitializeAsync();
        var list = await session.RequestAsync("tools/list");
        var status = await session.CallToolAsync("get_status");
        var unknown = await session.CallToolAsync("deploy", new JsonObject { ["name"] = "App Z" });
        session.CloseInput();
        var exitCode = await session.WaitForExitAsync();

        initialize.GetProperty("serverInfo").GetProperty("name").GetString().Should().Be("servicechecker");
        list.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().BeEquivalentTo(ToolNames);
        status.IsError.Should().BeFalse();
        status.Text.Should().Contain("App A");
        unknown.IsError.Should().BeTrue();
        unknown.Text.Should().Contain("App Z").And.Contain("App A");
        session.InvalidLines.Should().BeEmpty("standard output is reserved for the protocol");
        session.Lines.Should().HaveCountGreaterThanOrEqualTo(4);
        exitCode.Should().Be(0);
    }

    [Fact]
    public async Task S1_GetStatus_ListsProfileAndLocalItemsWithOrigin()
    {
        var profile = Path.Combine(_app.Folder("profile"), "team.json");
        File.WriteAllText(profile, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            services = new[] { new { name = "Profile Service Missing" } }
        }));
        _app.WriteConfig("settings.json", new { profilePath = profile });
        _app.WriteConfig("services.json", new object[]
        {
            new { name = "Local Service Missing", type = 0 },
            new { name = "http://localhost:1/live", type = 1 }
        });
        using var session = _app.StartSession();
        await session.InitializeAsync();

        var status = await session.CallToolAsync("get_status");

        status.IsError.Should().BeFalse();
        var lines = status.Text.Split('\n');
        lines.Should().Contain(l => l.Contains(profile));
        lines.Should().Contain(l => l.Contains("Profile Service Missing") && l.Contains("Profile"));
        lines.Should().Contain(l => l.Contains("Local Service Missing") && l.Contains("Local"));
        lines.Should().Contain(l => l.Contains("http://localhost:1/live") && l.Contains("REST endpoint"));
        session.InvalidLines.Should().BeEmpty();
    }

    [Fact]
    public async Task S29_WithoutAnyConfiguration_GetStatusReturnsEmptyListsAndAMessage()
    {
        using var session = _app.StartSession();
        await session.InitializeAsync();

        var status = await session.CallToolAsync("get_status");

        status.IsError.Should().BeFalse();
        status.Text.Should().Contain("Services: none").And.Contain("Deployments: none").And.Contain("Nothing is configured");
        session.InvalidLines.Should().BeEmpty();
    }

    [Fact]
    public async Task FetchPackages_OnRealFiles_ReturnsTheReportAndFetchesThePackage()
    {
        var (packagesRoot, _) = ConfigurePackage("exit x 0");
        using var session = _app.StartSession();
        await session.InitializeAsync();

        var fetch = await session.CallToolAsync("fetch_packages");

        fetch.IsError.Should().BeFalse(fetch.Text);
        fetch.Text.Should().Contain("Fetch: App A - Success");
        File.ReadAllText(Path.Combine(packagesRoot, "AppA", "AppA.dll")).Should().Be("version 1");
        session.InvalidLines.Should().BeEmpty();
    }

    [Fact]
    public async Task S40_PostDeployThatWritesStdoutAndReadsStdin_KeepsTheProtocolClean_AndTheNextRequestIsServed()
    {
        var (_, installDir) = ConfigurePackage($"read-stdin \"{_app.AppDirectory}\"");
        using var session = _app.StartSession();
        await session.InitializeAsync();

        var fetch = await session.CallToolAsync("fetch_packages", new JsonObject { ["names"] = new JsonArray("App A") });
        var deploy = await session.CallToolAsync("deploy", new JsonObject { ["name"] = "App A" });
        var status = await session.CallToolAsync("get_status");

        fetch.IsError.Should().BeFalse(fetch.Text);
        deploy.IsError.Should().BeFalse(deploy.Text);
        deploy.Text.Should().Contain("Deploy: App A - Success").And.Contain("READ 0");
        status.Text.Should().Contain("deployed 1.0.0");
        File.ReadAllText(Path.Combine(installDir, "AppA.dll")).Should().Be("version 1");
        session.InvalidLines.Should().BeEmpty("the post-deploy command must not write into the protocol stream");
    }

    [Fact]
    public async Task S40_ClientEndsTheSessionDuringDeploy_TheOperationFinishesAndTheStateIsConsistent()
    {
        var marker = Path.Combine(_app.Folder("markers"), "postdeploy");
        var (_, installDir) = ConfigurePackage($"sleep \"{_app.AppDirectory}\" 3000 \"{marker}\"");
        using var session = _app.StartSession();
        await session.InitializeAsync();
        (await session.CallToolAsync("fetch_packages")).IsError.Should().BeFalse();

        session.SendToolCall("deploy", new JsonObject { ["name"] = "App A" });
        await WaitForFileAsync(marker + ".started");
        session.CloseInput();
        var exitCode = await session.WaitForExitAsync(TimeSpan.FromSeconds(90));

        exitCode.Should().Be(0);
        File.Exists(marker + ".done").Should().BeTrue("the post-deploy command ran to its end");
        File.ReadAllText(Path.Combine(installDir, "AppA.dll")).Should().Be("version 1");

        using var state = JsonDocument.Parse(File.ReadAllText(Path.Combine(_app.AppDirectory, "deploy-state.json")));
        var deployment = state.RootElement.GetProperty("deployments").EnumerateObject().Single().Value;
        deployment.GetProperty("deployedVersion").GetString().Should().Be("1.0.0");
        deployment.GetProperty("installedSucceeded").GetBoolean().Should().BeTrue();
        deployment.GetProperty("backups").EnumerateArray()
            .Should().OnlyContain(b => b.GetProperty("status").GetString() != "pending", "no backup is left pending");

        var log = string.Concat(Directory.GetFiles(Path.Combine(_app.AppDirectory, "logs"), "operations-*.log").Select(File.ReadAllText));
        log.Should().Contain("\"operation\":\"deploy\"").And.Contain("mcp:deploy");
        session.InvalidLines.Should().BeEmpty();
    }

    [Fact]
    public async Task RunningMcpServer_BlocksTheSelfUpdateOfTheSameExecutable()
    {
        using var session = _app.StartSession();
        await session.InitializeAsync();

        var blocking = UpdateProcessGuard.FindBlockingProcessIds(
            _app.ExecutablePath, Environment.ProcessId, RunningProcess.FindByName("ServicesChecker"));

        blocking.Should().Contain(session.ProcessId);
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
}
