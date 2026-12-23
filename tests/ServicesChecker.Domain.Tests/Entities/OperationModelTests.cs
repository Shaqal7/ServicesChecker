using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Domain.Tests.Entities;

public class OperationModelTests
{
    [Fact]
    public void OperationScope_NamesDifferingOnlyInCase_AreEqualWithTheSameHash()
    {
        var a = OperationScope.Deployment("App A");
        var b = OperationScope.Deployment("APP a");

        a.Should().Be(b);
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Fact]
    public void OperationScope_SameNameDifferentKind_AreDifferent()
    {
        OperationScope.Source("App A").Should().NotBe(OperationScope.Deployment("App A"));
    }

    [Fact]
    public void OperationScope_ToString_IsKindAndName()
    {
        OperationScope.Source("App A").ToString().Should().Be("source:App A");
        OperationScope.Deployment("App A").ToString().Should().Be("deployment:App A");
    }

    [Fact]
    public void OperationMessage_SameCodeAndArguments_AreEqual()
    {
        var a = new OperationMessage("code", "x", "y");
        var b = new OperationMessage("code", new List<string> { "x", "y" });

        a.Should().Be(b);
        a.GetHashCode().Should().Be(b.GetHashCode());
        a.Should().NotBe(new OperationMessage("code", "x"));
        a.ToString().Should().Be("code(x, y)");
    }

    [Fact]
    public void DeployState_WithCaseInsensitiveKeys_RebuildsOrdinalDictionaries()
    {
        var state = new DeployState
        {
            Sources = new Dictionary<string, SourceState> { ["App A"] = new() { Version = "1" } },
            Deployments = new Dictionary<string, DeploymentState> { ["App A"] = new() }
        };

        state.WithCaseInsensitiveKeys();

        state.Sources.Should().ContainKey("app a");
        state.Deployments.Should().ContainKey("APP A");
    }

    [Fact]
    public void BackupRecord_DefaultStatus_IsPending()
    {
        new BackupRecord().Status.Should().Be(BackupStatus.Pending);
    }
}
