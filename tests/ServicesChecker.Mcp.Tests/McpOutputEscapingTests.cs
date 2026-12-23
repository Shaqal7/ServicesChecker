using FluentAssertions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Mcp.Tests.TestSupport;

namespace ServicesChecker.Mcp.Tests;

/// <summary>No tool output carries a hidden character of a configured or reported value.</summary>
public class McpOutputEscapingTests : IDisposable
{
    // A right-to-left override and a line break that would start a forged line.
    private const string Bad = "a\u202Eb\n- forged";
    private const string Shown = "a[U+202E]b[U+000A]- forged";

    private readonly ToolHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static void ShouldBeEscaped(string text)
    {
        var lines = text.Split(Environment.NewLine);
        lines.Should().OnlyContain(l => !DisplayText.HasHiddenCharacters(l.Replace("\t", string.Empty)) && !l.StartsWith("- forged"));
    }

    private static OperationReport HostileReport() => new()
    {
        Operation = DeploymentCodes.DeployOperation,
        Target = "target " + Bad,
        Status = OperationStatus.Warning,
        Errors = [new OperationMessage(DeploymentCodes.ServiceNotFound, "error " + Bad)],
        Warnings = [new OperationMessage(DeploymentCodes.ServiceNotFound, "warning " + Bad)],
        Steps = [new OperationStep(DeploymentCodes.StepStopService, ["step " + Bad], DateTimeOffset.Now, TimeSpan.Zero, StepResult.Success)],
        FileDifferences = [new FileDifference("relative " + Bad, "package " + Bad, "installed " + Bad, ["+\tdiff " + Bad], false)],
        CommandOutput = ["\toutput " + Bad]
    };

    [Fact]
    public async Task DeploymentReport_WritesHiddenCharactersAsCodePointsAndKeepsTabsOfContentLines()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        _harness.Deployments.Setup(d => d.DeployAsync("App A", false, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(HostileReport());

        var result = await _harness.CreateService().DeployAsync("App A", force: false, progress: null);

        ShouldBeEscaped(result.Text);
        foreach (var value in new[] { "target", "error", "warning", "step", "relative", "package", "installed", "diff", "output" })
            result.Text.Should().Contain($"{value} {Shown}");
        result.Text.Should().Contain("+\tdiff").And.Contain("\toutput");
    }

    [Fact]
    public async Task FetchReport_WritesHiddenCharactersAsCodePoints()
    {
        _harness.Configuration.WithSource("appA");
        _harness.Fetch.Setup(f => f.FetchAllAsync(false, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PackageFetchResult(HostileReport(), null, null, null)]);

        var result = await _harness.CreateService().FetchPackagesAsync(null, force: false, progress: null);

        ShouldBeEscaped(result.Text);
        result.Text.Should().Contain($"target {Shown}");
    }

    [Fact]
    public async Task UnknownName_WritesTheRequestedAndTheAllowedNamesEscaped()
    {
        _harness.Configuration.WithDeployment("allowed " + Bad, "appA");

        var result = await _harness.CreateService().RollbackAsync("asked " + Bad, progress: null);

        result.IsError.Should().BeTrue();
        ShouldBeEscaped(result.Text);
        result.Text.Should().Contain($"asked {Shown}").And.Contain($"allowed {Shown}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ServiceControl_WritesTheServiceNameAndTheReasonEscaped(bool succeeds)
    {
        var name = "service " + Bad;
        _harness.Configuration.WithService(name);
        _harness.Services.Setup(s => s.TryStartAsync(name, It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(succeeds
                ? ServiceControlResult.Success
                : new ServiceControlResult(ServiceControlOutcome.AccessDenied, "reason " + Bad));

        var result = await _harness.CreateService().StartServiceAsync(name);

        ShouldBeEscaped(result.Text);
        result.Text.Should().Contain($"service {Shown}");
        if (!succeeds)
            result.Text.Should().Contain($"reason {Shown}");
    }

    [Fact]
    public async Task ProgressNotification_WritesTheTargetAndArgumentsEscaped()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        _harness.Deployments.Setup(d => d.DeployAsync("App A", false, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, bool _, string? _, IProgress<OperationProgress>? progress, CancellationToken _) =>
            {
                progress!.Report(new OperationProgress("target " + Bad, DeploymentCodes.StepStopService, ["argument " + Bad]));
                return new OperationReport { Operation = DeploymentCodes.DeployOperation, Target = "App A" };
            });
        var messages = new List<string?>();

        await new ServicesCheckerTools(_harness.CreateService())
            .DeployAsync("App A", force: false, progress: new Collector(messages));

        var message = messages.Should().ContainSingle().Which!;
        DisplayText.HasHiddenCharacters(message).Should().BeFalse();
        message.Should().Contain($"target {Shown}").And.Contain($"argument {Shown}");
    }

    private sealed class Collector(List<string?> messages) : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value) => messages.Add(value.Message);
    }
}
