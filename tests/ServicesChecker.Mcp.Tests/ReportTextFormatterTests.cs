using System.Reflection;
using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Mcp.Formatting;

namespace ServicesChecker.Mcp.Tests;

public class ReportTextFormatterTests
{
    public static TheoryData<string> AllReportCodes()
    {
        var data = new TheoryData<string>();
        var codes = new[] { typeof(OperationCodes), typeof(PackageFetchCodes), typeof(DeploymentCodes) }
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Distinct();
        foreach (var code in codes)
            data.Add(code);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllReportCodes))]
    public void EveryReportCode_HasAnEnglishText(string code)
    {
        var hasText = ReportTextFormatter.HasText(code) || ReportTextFormatter.Operation(code) != code;

        hasText.Should().BeTrue($"the MCP server must turn the code '{code}' into English text");
    }

    [Fact]
    public void Message_FormatsTheArguments()
    {
        ReportTextFormatter.Message(new OperationMessage(OperationCodes.OperationInProgress, "App A"))
            .Should().Be("Another operation on App A is in progress.");
    }

    [Fact]
    public void Message_RollbackFailed_ListsEveryFile()
    {
        ReportTextFormatter.Message(new OperationMessage(DeploymentCodes.RollbackFailed, "a.dll", "b.dll"))
            .Should().Be("These files could not be restored: a.dll, b.dll. Services stay stopped.");
    }

    [Fact]
    public void Message_UnknownCode_ShowsTheCodeAndArguments()
    {
        ReportTextFormatter.Message(new OperationMessage("somethingNew", "x", "y")).Should().Be("somethingNew: x, y");
    }

    [Fact]
    public void Step_KillProcesses_ShowsOnlyTheProcessNames()
    {
        ReportTextFormatter.Step(DeploymentCodes.StepKillProcesses, ["AppA.exe", "AppA.Worker.exe", "2"])
            .Should().Be("Kill processes AppA.exe, AppA.Worker.exe");
    }

    [Fact]
    public void Step_CloseProcesses_ShowsTheProcessNamesAndCounts()
    {
        ReportTextFormatter.Step(DeploymentCodes.StepCloseProcesses, ["AppA.exe", "AppA.Tool.exe", "1", "2"])
            .Should().Be("Close programs AppA.exe, AppA.Tool.exe (closed: 1, killed: 2; not started again)");
    }

    [Fact]
    public void Progress_FileWithoutTotal_UsesTheShortText()
    {
        ReportTextFormatter.Progress(DeploymentCodes.ProgressFile, ["bin\\a.dll", "3", ""]).Should().Be("File 3: bin\\a.dll");
    }

    [Fact]
    public void Report_ContainsTitleStatusErrorsWarningsStepsDifferencesAndOutput()
    {
        var report = new OperationReport
        {
            Operation = DeploymentCodes.DeployOperation,
            Target = "App A",
            Status = OperationStatus.Failed,
            Steps =
            [
                new OperationStep(DeploymentCodes.StepStopService, ["AppA Service"], DateTimeOffset.Now, TimeSpan.FromSeconds(1.25), StepResult.Success),
                new OperationStep(DeploymentCodes.StepPostDeploy, [@"D:\Apps\AppA\AppA.Tool.exe", "/upgrade"], DateTimeOffset.Now, TimeSpan.FromSeconds(3), StepResult.Failed)
            ],
            Errors = [new OperationMessage(DeploymentCodes.PostDeployFailed, "3")],
            Warnings = [new OperationMessage(DeploymentCodes.EndpointNotResponding, "http://localhost:5000/live", "")],
            FileDifferences =
            [
                new FileDifference("AppA.exe.config", @"D:\Packages\AppA\AppA.exe.config", @"D:\Apps\AppA\AppA.exe.config", ["- a", "+ b"], Truncated: true),
                new FileDifference("logo.png", @"D:\Packages\AppA\logo.png", @"D:\Apps\AppA\logo.png", [], Truncated: false, Binary: true)
            ],
            CommandOutput = ["upgrading", "error 3"]
        };

        var text = ReportTextFormatter.Report(report);

        text.Should().StartWith("Deploy: App A - Failed");
        text.Should().Contain("Errors").And.Contain("The post-deploy command ended with exit code 3. Services stay stopped.");
        text.Should().Contain("Warnings").And.Contain("http://localhost:5000/live does not respond.");
        text.Should().Contain("OK - Stop service AppA Service (1.3 s)");
        text.Should().Contain(@"Failed - Run D:\Apps\AppA\AppA.Tool.exe /upgrade (3.0 s)");
        text.Should().Contain(@"AppA.exe.config: package D:\Packages\AppA\AppA.exe.config, installed D:\Apps\AppA\AppA.exe.config");
        text.Should().Contain("- a").And.Contain("+ b").And.Contain("(difference shortened)");
        text.Should().Contain("Binary file: no line difference.");
        text.Should().Contain("Command output").And.Contain("error 3");
    }
}
