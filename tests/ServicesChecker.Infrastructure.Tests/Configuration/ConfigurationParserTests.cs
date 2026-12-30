using System.Text.Json;
using FluentAssertions;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Tests.Configuration;

public class ConfigurationParserTests
{
    private const string ValidPackages = """
    {
      "packageSources": [
        { "name": "App A", "source": "\\\\server\\builds\\appA", "pick": "newestFolder",
          "inner": "AppA_*.zip", "action": "extract", "target": "AppA" },
        { "name": "App B", "source": "\\\\server\\builds\\appB", "pick": "newestFile",
          "pattern": "*.zip", "action": "extract", "target": "AppB" },
        { "name": "App B config", "source": "\\\\server\\config\\appB", "pick": "wholeFolder",
          "action": "copy", "target": "AppB-config" }
      ],
      "deployments": [
        { "name": "App B", "from": "App B", "installDir": "D:\\Apps\\AppB",
          "stopServices": ["AppB Host", "AppB Worker"], "killOnStopTimeout": ["AppB.Worker.exe"],
          "postDeploy": { "command": "D:\\Apps\\AppB\\AppB.Tool.exe", "args": "/upgrade", "timeoutSeconds": 600 },
          "verifyEndpoints": ["http://localhost:5000/live"], "keepBackups": 2 }
      ]
    }
    """;

    private static string Source(string overrides = "", string pick = "newestFile", string action = "extract", string target = "AppA")
        => $$"""{ "packageSources": [ { "name": "App A", "source": "\\\\server\\builds\\appA", "pick": "{{pick}}", "action": "{{action}}", "target": "{{target}}" {{overrides}} } ] }""";

    private static string Deploy(string overrides = "")
        => $$"""{ "deployments": [ { "name": "App A", "from": "App A", "installDir": "D:\\Apps\\AppA" {{overrides}} } ] }""";

    [Fact]
    public void ParsePackagesFile_SpecExample_ReadsAllEntriesWithoutProblems()
    {
        var result = ConfigurationParser.ParsePackagesFile(ValidPackages, "packages.json");

        result.Problems.Should().BeEmpty();
        result.Content!.PackageSources.Should().HaveCount(3);
        result.Content.PackageSources[0].Pick.Should().Be(PackagePick.NewestFolder);
        result.Content.PackageSources[2].Action.Should().Be(PackageAction.Copy);
        var deployment = result.Content.Deployments.Single();
        deployment.StopServices.Should().Equal("AppB Host", "AppB Worker");
        deployment.PostDeploy!.TimeoutSeconds.Should().Be(600);
        deployment.StopTimeoutSeconds.Should().Be(120);
        deployment.KeepBackups.Should().Be(2);
    }

    [Theory]
    [InlineData("""{ "packageSources": [ { "source": "\\\\s\\b", "pick": "newestFile", "action": "copy", "target": "A" } ] }""", "name")]
    [InlineData("""{ "packageSources": [ { "name": "A", "pick": "newestFile", "action": "copy", "target": "A" } ] }""", "source")]
    [InlineData("""{ "packageSources": [ { "name": "A", "source": "\\\\s\\b", "action": "copy", "target": "A" } ] }""", "pick")]
    [InlineData("""{ "packageSources": [ { "name": "A", "source": "\\\\s\\b", "pick": "newestFile", "target": "A" } ] }""", "action")]
    [InlineData("""{ "packageSources": [ { "name": "A", "source": "\\\\s\\b", "pick": "newestFile", "action": "copy" } ] }""", "target")]
    [InlineData("""{ "deployments": [ { "from": "A", "installDir": "D:\\x" } ] }""", "name")]
    [InlineData("""{ "deployments": [ { "name": "A", "installDir": "D:\\x" } ] }""", "from")]
    [InlineData("""{ "deployments": [ { "name": "A", "from": "A" } ] }""", "installDir")]
    public void Parse_MissingRequiredField_RejectsEntryNamingTheField(string json, string field)
    {
        var result = ConfigurationParser.ParsePackagesFile(json, "packages.json");

        result.Content!.PackageSources.Should().BeEmpty();
        result.Content.Deployments.Should().BeEmpty();
        result.Problems.Should().ContainSingle()
            .Which.Reason.Should().Contain(field);
    }

    [Fact]
    public void Parse_UnknownEnumValue_RejectsOnlyThatEntry()
    {
        const string json = """
        { "packageSources": [
          { "name": "Bad", "source": "\\\\s\\b", "pick": "sideways", "action": "copy", "target": "Bad" },
          { "name": "Good", "source": "\\\\s\\b", "pick": "wholeFolder", "action": "copy", "target": "Good" } ] }
        """;

        var result = ConfigurationParser.ParsePackagesFile(json, "packages.json");

        result.Content!.PackageSources.Select(s => s.Name).Should().Equal("Good");
        var problem = result.Problems.Should().ContainSingle().Subject;
        problem.File.Should().Be("packages.json");
        problem.Entry.Should().Contain("Bad");
        problem.Reason.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("\\\\AppA")]
    [InlineData("C:AppA")]
    [InlineData("C:\\\\AppA")]
    [InlineData("/AppA")]
    [InlineData("a\\\\..\\\\b")]
    [InlineData("..")]
    [InlineData("_staging")]
    [InlineData("_backups\\\\x")]
    [InlineData("")]
    public void Parse_InvalidTarget_IsRejectedWithProblem(string target)
    {
        var result = ConfigurationParser.ParsePackagesFile(Source(target: target, action: "copy"), "packages.json");

        result.Content!.PackageSources.Should().BeEmpty();
        result.Problems.Should().ContainSingle().Which.Reason.Should().Contain("target");
    }

    [Theory]
    [InlineData("AppA")]
    [InlineData("apps\\\\AppA")]
    [InlineData("App_A")]
    public void Parse_ValidTarget_IsAccepted(string target)
    {
        var result = ConfigurationParser.ParsePackagesFile(Source(target: target, action: "copy"), "packages.json");

        result.Problems.Should().BeEmpty();
        result.Content!.PackageSources.Should().ContainSingle();
    }

    [Fact]
    public void Parse_ExtractWithoutZipFile_IsRejected()
    {
        var wholeFolder = ConfigurationParser.ParsePackagesFile(Source(pick: "wholeFolder", action: "extract"), "p");
        var folderNoInner = ConfigurationParser.ParsePackagesFile(Source(pick: "newestFolder", action: "extract"), "p");
        var fileNotZip = ConfigurationParser.ParsePackagesFile(Source(", \"pattern\": \"*.tar\"", "newestFile", "extract"), "p");

        foreach (var result in new[] { wholeFolder, folderNoInner, fileNotZip })
        {
            result.Content!.PackageSources.Should().BeEmpty();
            result.Problems.Should().ContainSingle().Which.Reason.Should().Contain("zip");
        }
    }

    [Fact]
    public void Parse_InnerWithoutNewestFolder_IsRejected()
    {
        var result = ConfigurationParser.ParsePackagesFile(Source(", \"inner\": \"x.zip\"", "newestFile", "extract"), "p");

        result.Content!.PackageSources.Should().BeEmpty();
        result.Problems.Should().ContainSingle().Which.Reason.Should().Contain("inner");
    }

    [Fact]
    public void Parse_ExtractFromNewestFolderWithZipInner_IsAccepted()
    {
        var result = ConfigurationParser.ParsePackagesFile(Source(", \"inner\": \"AppA_*.zip\"", "newestFolder", "extract"), "p");

        result.Problems.Should().BeEmpty();
        result.Content!.PackageSources.Should().ContainSingle();
    }

    [Theory]
    [InlineData("\"installDir\": \"AppA\"", "installDir")]
    [InlineData("\"stopTimeoutSeconds\": 0", "stopTimeoutSeconds")]
    [InlineData("\"startTimeoutSeconds\": -1", "startTimeoutSeconds")]
    [InlineData("\"verifyTimeoutSeconds\": 0", "verifyTimeoutSeconds")]
    [InlineData("\"keepBackups\": 0", "keepBackups")]
    [InlineData("\"stopServices\": [\"Svc\", \"\"]", "stopServices")]
    [InlineData("\"killOnStopTimeout\": [\" \"]", "killOnStopTimeout")]
    [InlineData("\"closeProcesses\": [\"AppA.exe\", \" \"]", "closeProcesses")]
    [InlineData("\"closeProcesses\": [null]", "closeProcesses")]
    [InlineData("\"closeProcesses\": [\".exe\"]", "closeProcesses")]
    [InlineData("\"closeProcesses\": [\"bin\\\\AppA.exe\"]", "closeProcesses")]
    [InlineData("\"closeProcesses\": [\"AppA*\"]", "closeProcesses")]
    [InlineData("\"postDeploy\": { \"command\": \"tool.exe\" }", "postDeploy.command")]
    [InlineData("\"postDeploy\": { \"command\": \"D:\\\\t.exe\", \"timeoutSeconds\": 0 }", "postDeploy.timeoutSeconds")]
    public void Parse_InvalidDeploymentValue_IsRejectedWithReason(string field, string expectedInReason)
    {
        var json = Deploy(", " + field);
        if (field.StartsWith("\"installDir\""))
            json = json.Replace("\"installDir\": \"D:\\\\Apps\\\\AppA\"", field).Replace(", " + field, string.Empty);

        var result = ConfigurationParser.ParsePackagesFile(json, "packages.json");

        result.Content!.Deployments.Should().BeEmpty();
        result.Problems.Should().ContainSingle().Which.Reason.Should().Contain(expectedInReason);
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"closeProcesses\": null")]
    [InlineData(", \"closeProcesses\": []")]
    public void Parse_DeploymentWithoutProgramsToClose_IsAccepted(string field)
    {
        var result = ConfigurationParser.ParsePackagesFile(Deploy(field), "packages.json");

        result.Problems.Should().BeEmpty();
        result.Content!.Deployments.Should().ContainSingle().Which.CloseProcesses.Should().BeEmpty();
    }

    [Fact]
    public void Parse_ProgramsToClose_AreRead()
    {
        var result = ConfigurationParser.ParsePackagesFile(
            Deploy(", \"closeProcesses\": [\"AppA.exe\", \"AppA.Tool\"]"), "packages.json");

        result.Problems.Should().BeEmpty();
        result.Content!.Deployments.Should().ContainSingle().Which.CloseProcesses.Should().Equal("AppA.exe", "AppA.Tool");
    }

    [Fact]
    public void Parse_DuplicateKeyInSameFile_KeepsFirstAndReportsSecond()
    {
        const string json = """
        { "packageSources": [
          { "name": "App A", "source": "\\\\s\\b", "pick": "wholeFolder", "action": "copy", "target": "A1" },
          { "name": "app a", "source": "\\\\s\\c", "pick": "wholeFolder", "action": "copy", "target": "A2" } ] }
        """;

        var result = ConfigurationParser.ParsePackagesFile(json, "packages.json");

        result.Content!.PackageSources.Should().ContainSingle().Which.Target.Should().Be("A1");
        result.Problems.Should().ContainSingle().Which.Reason.Should().Contain("duplicate");
    }

    [Fact]
    public void ParsePackagesFile_BrokenJson_ReportsFailureReason()
    {
        var result = ConfigurationParser.ParsePackagesFile("{ not json", "packages.json");

        result.Content.Should().BeNull();
        result.FailureReason.Should().Contain("JSON");
    }

    [Fact]
    public void ParseProfile_ReadsAllFourSectionsAndDefaultsSchemaToOne()
    {
        const string json = """
        { "services": [ { "name": "Svc A" }, { "name": "" } ],
          "logFiles": [ { "filePath": "D:\\logs\\a.log" }, { } ],
          "packageSources": [], "deployments": [] }
        """;

        var result = ConfigurationParser.ParseProfile(json, "profile.json");

        result.FailureReason.Should().BeNull();
        result.Content!.Services.Select(s => s.Name).Should().Equal("Svc A");
        result.Content.LogFiles.Select(l => l.FilePath).Should().Equal("D:\\logs\\a.log");
        result.Problems.Should().HaveCount(2);
        result.Problems.Should().OnlyContain(p => p.File == "profile.json" && p.Reason.Length > 0);
    }

    [Theory]
    [InlineData(@"logs\a.log")]
    [InlineData(@"\logs\a.log")]
    [InlineData(@"D:\logs\x\..\..\victim.db")]
    [InlineData(@"D:\logs\.\a.log")]
    [InlineData("D:\\logs\\x\u202Egol.ppa\\a.log")]
    [InlineData("D:\\logs\\a\u0007.log")]
    public void ParseProfile_LogFilePathThatIsNotAPlainAbsolutePath_IsRejectedWithProblem(string path)
    {
        var json = $$"""{ "logFiles": [ { "filePath": {{JsonSerializer.Serialize(path)}}, "fileName": "a.log" }, { "filePath": "D:\\logs\\b.log" } ] }""";

        var result = ConfigurationParser.ParseProfile(json, "profile.json");

        result.Content!.LogFiles.Select(l => l.FilePath).Should().Equal(@"D:\logs\b.log");
        result.Problems.Should().ContainSingle().Which.Reason.Should().Contain("filePath");
    }

    [Theory]
    [InlineData("a\u202Egol.txt")]
    [InlineData("a.log\n- forged")]
    public void ParseProfile_LogFileNameWithControlOrFormattingCharacters_IsRejectedWithProblem(string name)
    {
        var json = $$"""{ "logFiles": [ { "filePath": "D:\\logs\\a.log", "fileName": {{JsonSerializer.Serialize(name)}} }, { "filePath": "D:\\logs\\b.log" } ] }""";

        var result = ConfigurationParser.ParseProfile(json, "profile.json");

        result.Content!.LogFiles.Should().ContainSingle().Which.FilePath.Should().Be(@"D:\logs\b.log");
        result.Problems.Should().ContainSingle().Which.Reason.Should().Contain("fileName");
    }

    [Theory]
    [InlineData("fileName", @"a\udb40\udc41.log")]
    [InlineData("fileName", @"a\ud800.log")]
    [InlineData("filePath", @"D:\\logs\\a\udb40\udc41.log")]
    [InlineData("filePath", @"D:\\logs\\a\ud800.log")]
    public void ParseProfile_LogFileWithInvisibleCodePointOrUnpairedSurrogate_IsRejectedAndTheRestIsRead(string property, string json)
    {
        var path = property == "filePath" ? json : @"D:\\logs\\a.log";
        var name = property == "fileName" ? json : "a.log";
        var profile = $$"""{ "logFiles": [ { "filePath": "{{path}}", "fileName": "{{name}}" }, { "filePath": "D:\\logs\\b.log" } ] }""";

        var result = ConfigurationParser.ParseProfile(profile, "profile.json");

        result.FailureReason.Should().BeNull();
        result.Content!.LogFiles.Should().ContainSingle().Which.FilePath.Should().Be(@"D:\logs\b.log");
        result.Problems.Should().ContainSingle();
    }

    [Theory]
    [InlineData(@"D:\Apps\AppB\logs\appB.log")]
    [InlineData(@"\\server\logs\app.log")]
    [InlineData(@"D:\logs\app..old.log")]
    public void ParseProfile_PlainAbsoluteLogFilePath_IsAccepted(string path)
    {
        var json = $$"""{ "logFiles": [ { "filePath": {{JsonSerializer.Serialize(path)}} } ] }""";

        var result = ConfigurationParser.ParseProfile(json, "profile.json");

        result.Content!.LogFiles.Select(l => l.FilePath).Should().Equal(path);
        result.Problems.Should().BeEmpty();
    }

    [Fact]
    public void ParseProfile_NewerSchemaVersion_FailsAskingToUpdateTheApplication()
    {
        var result = ConfigurationParser.ParseProfile("{ \"schemaVersion\": 2, \"services\": [] }", "profile.json");

        result.Content.Should().BeNull();
        result.FailureReason.Should().Contain("update the application");
    }

    [Fact]
    public void ParseProfile_ExplicitSchemaVersionOne_IsAccepted()
    {
        var result = ConfigurationParser.ParseProfile("{ \"schemaVersion\": 1 }", "profile.json");

        result.Content.Should().NotBeNull();
        result.FailureReason.Should().BeNull();
    }

    [Fact]
    public void ParseProfile_SectionNotAnArray_ReportsProblemAndKeepsOtherSections()
    {
        const string json = """{ "services": { "name": "x" }, "logFiles": [ { "filePath": "D:\\a.log" } ] }""";

        var result = ConfigurationParser.ParseProfile(json, "profile.json");

        result.Content!.Services.Should().BeEmpty();
        result.Content.LogFiles.Should().ContainSingle();
        result.Problems.Should().ContainSingle().Which.Entry.Should().Be("services");
    }
}
