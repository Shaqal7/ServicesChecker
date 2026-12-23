using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Mcp.Tests.TestSupport;

namespace ServicesChecker.Mcp.Tests;

public class ServicesCheckerToolsTests : IDisposable
{
    private static readonly string[] ToolNames =
        ["get_status", "start_service", "stop_service", "fetch_packages", "deploy", "update", "rollback"];

    private readonly ToolHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static List<Tool> RegisteredTools()
    {
        var services = new ServiceCollection();
        services.AddServicesCheckerMcp();
        using var provider = services.BuildServiceProvider();
        return provider.GetServices<McpServerTool>().Select(t => t.ProtocolTool).ToList();
    }

    [Fact]
    public void S28_Registration_ExposesSevenToolsWithDescriptionsAndAnnotations()
    {
        var tools = RegisteredTools();

        tools.Select(t => t.Name).Should().BeEquivalentTo(ToolNames);
        tools.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.Description));

        var status = tools.Single(t => t.Name == "get_status");
        status.Annotations!.ReadOnlyHint.Should().BeTrue();
        status.Annotations.DestructiveHint.Should().BeFalse();

        foreach (var tool in tools.Where(t => t.Name != "get_status"))
        {
            tool.Annotations.Should().NotBeNull(tool.Name);
            tool.Annotations!.ReadOnlyHint.Should().BeFalse(tool.Name);
            tool.Annotations.DestructiveHint.Should().BeTrue(tool.Name);
        }
    }

    [Fact]
    public void Registration_ToolArgumentsAreOnlyConfigurationNamesAndFlags()
    {
        var allowed = new[] { "name", "names", "force" };

        foreach (var tool in RegisteredTools())
        {
            var properties = tool.InputSchema.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object
                ? p.EnumerateObject().Select(x => x.Name).ToList()
                : [];
            properties.Should().BeSubsetOf(allowed, $"{tool.Name} must not take paths, commands or process names");
        }
    }

    [Fact]
    public void Registration_UsesTheSharedInfrastructureRegistration()
    {
        var services = new ServiceCollection();
        services.AddServicesCheckerMcp();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<McpToolService>().Should().NotBeNull();
        provider.GetRequiredService<IDeploymentService>().Should().NotBeNull();
    }

    [Fact]
    public async Task Deploy_ForwardsOperationProgressAsProgressNotifications()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        _harness.Deployments.Setup(d => d.DeployAsync("App A", false, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, bool _, string? _, IProgress<OperationProgress>? progress, CancellationToken _) =>
            {
                progress!.Report(new OperationProgress("App A", DeploymentCodes.StepStopService, ["AppA Service"]));
                progress.Report(new OperationProgress("App A", DeploymentCodes.ProgressFile, ["bin\\a.dll", "1", "2"]));
                return new OperationReport { Operation = DeploymentCodes.DeployOperation, Target = "App A", Status = OperationStatus.Success };
            });
        var notifications = new List<ProgressNotificationValue>();
        var tools = new ServicesCheckerTools(_harness.CreateService());

        var result = await tools.DeployAsync("App A", force: false, progress: new SynchronousProgress(notifications.Add));

        result.IsError.Should().NotBe(true);
        notifications.Select(n => n.Message).Should().Equal("App A: Stop service AppA Service", "App A: File 1 of 2: bin\\a.dll");
        notifications.Select(n => n.Progress).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task ToolError_IsReturnedAsAnErrorResultWithText()
    {
        var tools = new ServicesCheckerTools(_harness.CreateService());

        var result = await tools.RollbackAsync("Missing");

        result.IsError.Should().BeTrue();
        result.Content.OfType<TextContentBlock>().Single().Text.Should().Contain("Missing");
    }

    private sealed class SynchronousProgress(Action<ProgressNotificationValue> report) : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value) => report(value);
    }
}
