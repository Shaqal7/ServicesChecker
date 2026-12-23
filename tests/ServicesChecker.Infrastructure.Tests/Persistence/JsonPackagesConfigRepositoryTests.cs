using FluentAssertions;
using ServicesChecker.Infrastructure.Persistence;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Persistence;

public class JsonPackagesConfigRepositoryTests : IDisposable
{
    private readonly TempAppDirectory _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task GetAsync_FileMissing_ReturnsEmptyListsWithoutProblems()
    {
        var content = await new JsonPackagesConfigRepository(_app.FileSystem).GetAsync();

        content.PackageSources.Should().BeEmpty();
        content.Deployments.Should().BeEmpty();
        content.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAsync_ValidFile_ReturnsEntries()
    {
        _app.Write("packages.json", """
        { "packageSources": [ { "name": "App A", "source": "D:\\share\\a", "pick": "wholeFolder", "action": "copy", "target": "AppA" } ],
          "deployments": [ { "name": "App A", "from": "App A", "installDir": "D:\\Apps\\AppA" } ] }
        """);

        var content = await new JsonPackagesConfigRepository(_app.FileSystem).GetAsync();

        content.PackageSources.Should().ContainSingle();
        content.Deployments.Should().ContainSingle();
        content.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAsync_BrokenJson_ReturnsEmptyListsAndOneProblem()
    {
        _app.Write("packages.json", "{ nope");

        var content = await new JsonPackagesConfigRepository(_app.FileSystem).GetAsync();

        content.PackageSources.Should().BeEmpty();
        content.Problems.Should().ContainSingle().Which.File.Should().Be("packages.json");
    }

    [Fact]
    public async Task GetAsync_InvalidEntry_IsReportedAndOtherEntriesKept()
    {
        _app.Write("packages.json", """
        { "packageSources": [
            { "name": "Bad", "source": "D:\\s", "pick": "wholeFolder", "action": "copy", "target": "..\\x" },
            { "name": "Good", "source": "D:\\s", "pick": "wholeFolder", "action": "copy", "target": "Good" } ] }
        """);

        var content = await new JsonPackagesConfigRepository(_app.FileSystem).GetAsync();

        content.PackageSources.Select(s => s.Name).Should().Equal("Good");
        content.Problems.Should().ContainSingle();
    }
}
