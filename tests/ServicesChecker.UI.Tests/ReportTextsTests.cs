using System.Globalization;
using System.Reflection;
using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Mcp;
using ServicesChecker.UI.Resources;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests;

public class ReportTextsTests
{
    public static TheoryData<string> Codes()
    {
        var data = new TheoryData<string>();
        var codes = new[] { typeof(DeploymentCodes), typeof(PackageFetchCodes), typeof(OperationCodes), typeof(McpCodes) }
            .SelectMany(Constants)
            .Where(f => !f.Name.EndsWith("Operation", StringComparison.Ordinal) && f.Name != nameof(McpCodes.ToolCallPrefix))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Distinct();
        foreach (var code in codes)
            data.Add(code);
        return data;
    }

    /// <summary>Operations of the reports, also the tool call entries of the MCP server (<c>mcp:&lt;tool&gt;</c>).</summary>
    public static TheoryData<string> Operations()
    {
        var data = new TheoryData<string>();
        var operations = new[] { typeof(DeploymentCodes), typeof(PackageFetchCodes), typeof(OperationCodes) }
            .SelectMany(Constants)
            .Where(f => f.Name.EndsWith("Operation", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Concat(Constants(typeof(ToolNames)).Select(f => McpCodes.ToolCallPrefix + (string)f.GetRawConstantValue()!))
            .Distinct();
        foreach (var operation in operations)
            data.Add(operation);
        return data;
    }

    private static IEnumerable<FieldInfo> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.FieldType == typeof(string));

    [Theory]
    [MemberData(nameof(Operations))]
    public void EveryOperation_HasANameInTheResources(string operation)
    {
        var name = Strings.Find("Operation_" + operation);

        name.Should().NotBeNullOrWhiteSpace($"operation '{operation}' needs an Operation_ resource entry");
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public void EveryReportCode_HasATextInTheResources(string code)
    {
        var text = ReportTexts.HasText(code);

        text.Should().BeTrue($"code '{code}' needs a Message_ or Step_ resource entry");
    }

    [Fact]
    public void ProfileStateCached_WithAReasonThatEndsWithAPeriod_HasNoDoubledPunctuation()
    {
        var text = string.Format(Strings.ProfileStateCached, "Could not find file 'team.json'.", "2026-01-01 10:00");

        text.Should().Contain("Using the copy saved on 2026-01-01 10:00.").And.EndWith("'team.json'.")
            .And.NotContain(".)");
    }

    [Fact]
    public void ReportStepDuration_IsFormattedForTheEnglishInterface_WhateverTheSystemCulture()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
        try
        {
            var report = new OperationReport
            {
                Operation = DeploymentCodes.DeployOperation,
                Target = "App A",
                Status = OperationStatus.Success
            };
            report.Steps.Add(new OperationStep(
                DeploymentCodes.ServiceNotStarted, [], DateTimeOffset.Now, TimeSpan.FromMilliseconds(1500), StepResult.Success));

            new ReportViewModel(report).Steps.Should().ContainSingle().Which.Should().Contain("1.5 s").And.NotContain("1,5");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Message_FillsTheArgumentsAndToleratesMissingOnes()
    {
        ReportTexts.Message(new OperationMessage(DeploymentCodes.ServiceNotStarted, "Svc A", "timeout"))
            .Should().Contain("Svc A").And.Contain("timeout");
        ReportTexts.Message(new OperationMessage(DeploymentCodes.ServiceNotStarted)).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Message_RollbackFailed_ListsEveryFile()
    {
        ReportTexts.Message(new OperationMessage(DeploymentCodes.RollbackFailed, "a.dll", "b.dll"))
            .Should().Contain("a.dll").And.Contain("b.dll");
    }

    [Fact]
    public void Message_UnknownCode_KeepsTheCodeAndArguments()
    {
        ReportTexts.Message(new OperationMessage("somethingNew", "x")).Should().Contain("somethingNew").And.Contain("x");
    }

    [Theory]
    [InlineData(DeploymentCodes.StepListFiles)]
    [InlineData(DeploymentCodes.StepCompareFiles)]
    public void Progress_AStepThatHasOnlyStarted_ShowsNoEmptyPlaceholders(string code)
    {
        ReportTexts.Progress(code, []).Should().NotBeNullOrWhiteSpace().And.NotContain("(");
    }

    [Fact]
    public void KillProcesses_ShowsEveryNameWhileRunningAndInTheReport()
    {
        ReportTexts.Progress(DeploymentCodes.StepKillProcesses, ["first", "second"])
            .Should().Contain("first, second");
        ReportTexts.Step(DeploymentCodes.StepKillProcesses, ["first", "second", "7"])
            .Should().Contain("first, second").And.NotContain("7");
    }

    [Fact]
    public void CloseProcesses_ShowsEveryNameWhileRunningAndTheCountsInTheReport()
    {
        ReportTexts.Progress(DeploymentCodes.StepCloseProcesses, ["first", "second"])
            .Should().Be("Closing programs first, second");
        ReportTexts.Step(DeploymentCodes.StepCloseProcesses, ["first", "second", "3", "1"])
            .Should().Be("Close programs first, second (closed: 3, killed: 1; not started again)");
    }

    [Fact]
    public void Progress_ARestoredFileWithoutATotal_ShowsNoTotal()
    {
        ReportTexts.Progress(DeploymentCodes.ProgressFile, ["a.dll", "3", ""]).Should().Be("File 3: a.dll");
    }

    [Fact]
    public void Status_EveryValueHasAText()
    {
        foreach (var status in Enum.GetValues<OperationStatus>())
            ReportTexts.Status(status).Should().NotBeNullOrWhiteSpace().And.NotStartWith("[");
    }
}
