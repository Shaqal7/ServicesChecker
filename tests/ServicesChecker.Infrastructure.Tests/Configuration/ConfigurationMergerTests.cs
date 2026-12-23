using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Tests.Configuration;

public class ConfigurationMergerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "sc_work_root");

    private static PackageSource Src(string name, string target) => new()
    {
        Name = name, Source = @"\\server\builds\" + name, Pick = PackagePick.WholeFolder,
        Action = PackageAction.Copy, Target = target
    };

    private static Deployment Dep(string name, string from) => new() { Name = name, From = from, InstallDir = @"D:\Apps\" + name };

    private static ProfileLoadResult Loaded(ProfileContent content) =>
        new() { State = ProfileState.Loaded, Content = content, Path = @"\\server\profile.json" };

    private static MergedConfiguration Merge(
        ProfileContent? profile = null,
        IReadOnlyList<ServiceInfo>? services = null,
        IReadOnlyList<LogFileInfo>? logs = null,
        IReadOnlyList<PackageSource>? sources = null,
        IReadOnlyList<Deployment>? deployments = null,
        string? root = null) =>
        ConfigurationMerger.Merge(
            profile is null ? new ProfileLoadResult() : Loaded(profile),
            services ?? [], logs ?? [], sources ?? [], deployments ?? [], root, []);

    [Fact]
    public void Merge_ProfileAndLocalItems_CarryTheirOrigin()
    {
        var profile = new ProfileContent { Services = [new ServiceInfo { Name = "From Profile" }] };

        var merged = Merge(profile, services: [new ServiceInfo { Name = "From Local" }]);

        merged.Services.Select(s => (s.Item.Name, s.Origin)).Should().BeEquivalentTo(
            [("From Profile", ItemOrigin.Profile), ("From Local", ItemOrigin.Local)]);
    }

    [Fact]
    public void Merge_LocalItemWithProfileKey_ReplacesItWholeAsLocalOverride()
    {
        var profile = new ProfileContent
        {
            Services = [new ServiceInfo { Name = "Svc A", IsConnectingToDb = false }]
        };

        var merged = Merge(profile, services: [new ServiceInfo { Name = "svc a", IsConnectingToDb = true }]);

        var only = merged.Services.Should().ContainSingle().Subject;
        only.Origin.Should().Be(ItemOrigin.LocalOverride);
        only.Item.Name.Should().Be("svc a");
        only.Item.IsConnectingToDb.Should().BeTrue();
    }

    [Fact]
    public void Merge_LogFilesAreKeyedByPathIgnoringCase()
    {
        var profile = new ProfileContent { LogFiles = [new LogFileInfo { FilePath = @"D:\Logs\A.log" }] };

        var merged = Merge(profile, logs: [new LogFileInfo { FilePath = @"d:\logs\a.LOG" }]);

        merged.LogFiles.Should().ContainSingle().Which.Origin.Should().Be(ItemOrigin.LocalOverride);
    }

    [Fact]
    public void Merge_LocalDeploymentMayUseSourceFromProfile()
    {
        var profile = new ProfileContent { PackageSources = [Src("App A", "AppA")] };

        var merged = Merge(profile, deployments: [Dep("App A", "app a")], root: Root);

        merged.Problems.Should().BeEmpty();
        merged.Deployments.Should().ContainSingle();
    }

    [Fact]
    public void Merge_ProfileDeploymentMayUseLocalSource()
    {
        var profile = new ProfileContent { Deployments = [Dep("App A", "App A")] };

        var merged = Merge(profile, sources: [Src("App A", "AppA")], root: Root);

        merged.Problems.Should().BeEmpty();
        merged.Deployments.Should().ContainSingle().Which.Origin.Should().Be(ItemOrigin.Profile);
    }

    [Fact]
    public void Merge_DeploymentWithUnknownSource_IsRejectedWithProblem()
    {
        var merged = Merge(deployments: [Dep("App A", "Missing")], root: Root);

        merged.Deployments.Should().BeEmpty();
        var problem = merged.Problems.Should().ContainSingle().Subject;
        problem.Entry.Should().Contain("App A");
        problem.Reason.Should().Contain("Missing");
    }

    [Fact]
    public void Merge_SameTargetInTwoSources_RejectsBothWithProblems()
    {
        var merged = Merge(sources: [Src("One", "Shared"), Src("Two", "shared"), Src("Three", "Other")], root: Root);

        merged.PackageSources.Select(s => s.Item.Name).Should().Equal("Three");
        merged.Problems.Should().HaveCount(2);
        merged.Problems.Select(p => p.Entry).Should().Contain(e => e.Contains("One"))
            .And.Contain(e => e.Contains("Two"));
    }

    [Fact]
    public void Merge_TargetNestedInAnotherTarget_RejectsBothWithProblems()
    {
        var merged = Merge(sources: [Src("Outer", "Apps"), Src("Inner", @"Apps\Sub"), Src("Sibling", "Apps2")], root: Root);

        merged.PackageSources.Select(s => s.Item.Name).Should().Equal("Sibling");
        merged.Problems.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(@".\AppA")]
    [InlineData("./AppA")]
    [InlineData("AppA.")]
    [InlineData("AppA ")]
    [InlineData(@"AppA\.")]
    [InlineData(@"Other\..\AppA")]
    public void Merge_TargetSpelledDifferentlyButResolvingToTheSameFolder_RejectsBothWithProblems(string spelling)
    {
        var withRoot = Merge(sources: [Src("One", "AppA"), Src("Two", spelling), Src("Three", "AppB")], root: Root);
        var withoutRoot = Merge(sources: [Src("One", "AppA"), Src("Two", spelling), Src("Three", "AppB")], root: null);

        withRoot.PackageSources.Select(s => s.Item.Name).Should().Equal("Three");
        withRoot.Problems.Should().HaveCount(2);
        withoutRoot.PackageSources.Select(s => s.Item.Name).Should().Equal("Three");
        withoutRoot.Problems.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(@".\AppA\Sub")]
    [InlineData(@"AppA.\Sub")]
    public void Merge_TargetNestedUnderADifferentSpellingOfAnotherTarget_RejectsBothWithProblems(string spelling)
    {
        var merged = Merge(sources: [Src("Outer", "AppA"), Src("Inner", spelling), Src("Sibling", "AppA2")], root: Root);

        merged.PackageSources.Select(s => s.Item.Name).Should().Equal("Sibling");
        merged.Problems.Should().HaveCount(2);
    }

    [Fact]
    public void Merge_NoPackagesRoot_SkipsContainmentCheckButKeepsSources()
    {
        var merged = Merge(sources: [Src("One", "One")], root: null);

        merged.PackageSources.Should().ContainSingle();
        merged.PackagesRoot.Should().BeNull();
    }

    [Fact]
    public void Merge_ProblemsFromInputs_ArePreservedFirst()
    {
        var input = new ConfigProblem("packages.json", "x", "bad");

        var merged = ConfigurationMerger.Merge(new ProfileLoadResult(), [], [], [], [], null, [input]);

        merged.Problems.Should().ContainSingle().Which.Should().Be(input);
    }
}
