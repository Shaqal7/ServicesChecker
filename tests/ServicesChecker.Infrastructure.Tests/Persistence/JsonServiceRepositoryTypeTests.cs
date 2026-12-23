using System.Text.Json;
using FluentAssertions;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Persistence;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Persistence;

/// <summary>The service type in services.json: a number as the application writes it, or a name (SC-1 T9 F2).</summary>
public sealed class JsonServiceRepositoryTypeTests : IDisposable
{
    private readonly TempAppDirectory _app = new();

    public void Dispose() => _app.Dispose();

    private JsonServiceRepository Repository() => new(_app.FileSystem);

    [Fact]
    public async Task GetAllAsync_NumericType_IsReadAsBefore()
    {
        _app.Write("services.json", """[ { "name": "App A", "type": 0 }, { "name": "http://localhost:5000/live", "type": 1 } ]""");

        var services = await Repository().GetAllAsync();

        services.Select(s => s.Type).Should().Equal(ServiceType.WindowsService, ServiceType.RestEndpoint);
    }

    [Theory]
    [InlineData("restEndpoint")]
    [InlineData("RestEndpoint")]
    [InlineData("RESTENDPOINT")]
    public async Task GetAllAsync_TypeName_IsReadIgnoringCase(string name)
    {
        _app.Write("services.json", $$"""[ { "name": "http://localhost:5000/live", "type": "{{name}}" } ]""");

        var services = await Repository().GetAllAsync();

        services.Should().ContainSingle().Which.Type.Should().Be(ServiceType.RestEndpoint);
    }

    [Fact]
    public async Task SaveAllAsync_AfterReadingATypeName_WritesTheNumber()
    {
        _app.Write("services.json", """[ { "name": "App A", "type": "restEndpoint" } ]""");
        var repository = Repository();

        await repository.SaveAllAsync(await repository.GetAllAsync());

        _app.Read("services.json").Should().Contain("\"type\": 1");
    }

    private const string FileWithUnknownType = """
        [
          { "name": "App A", "type": 0 },
          { "name": "App B", "type": "queue", "note": "kept" },
          { "name": "App C", "type": 0 }
        ]
        """;

    [Fact]
    public async Task UnknownTypeName_RejectsOnlyThatEntryAndReportsIt()
    {
        _app.Write("services.json", FileWithUnknownType);

        var merged = await MergedAsync();

        merged.Services.Select(s => s.Item.Name).Should().Equal("App A", "App C");
        var problem = merged.Problems.Should().ContainSingle().Which;
        problem.File.Should().Be("services.json");
        problem.Entry.Should().Be("services[1] \"App B\"");
        problem.Reason.Should().Contain("type");
    }

    [Fact]
    public async Task EveryWrite_KeepsTheRejectedEntryAsItWas()
    {
        _app.Write("services.json", FileWithUnknownType);
        var repository = Repository();

        await repository.AddAsync(new ServiceInfo { Name = "App D" });
        await repository.RemoveAsync("App A");
        await repository.UpdateAsync(new ServiceInfo { Name = "App C", Version = "2" });
        await repository.SaveAllAsync(await repository.GetAllAsync());

        using var document = JsonDocument.Parse(_app.Read("services.json"));
        var entries = document.RootElement.EnumerateArray().ToList();
        entries.Select(e => e.GetProperty("name").GetString()).Should().Equal("App C", "App B", "App D");
        entries[1].GetProperty("type").GetString().Should().Be("queue");
        entries[1].GetProperty("note").GetString().Should().Be("kept");
    }

    [Theory]
    [InlineData("""[ { "name": "App A" }, null ]""")]
    [InlineData("""[ { "name": "App A" }, { "name": "App B", "isConnectingToDb": "yes" } ]""")]
    public async Task OtherUnreadableEntry_IsReportedAndTheRestLoads(string json)
    {
        _app.Write("services.json", json);

        var merged = await MergedAsync();

        merged.Services.Should().ContainSingle().Which.Item.Name.Should().Be("App A");
        merged.Problems.Should().ContainSingle().Which.Entry.Should().StartWith("services[1]");
    }

    [Fact]
    public async Task DuplicateNameAfterARejectedEntry_IsReportedWithItsIndexInTheFile()
    {
        _app.Write("services.json", """[ { "name": "App A" }, { "name": "App B", "type": "queue" }, { "name": "App C" }, { "name": "app a" } ]""");

        var merged = await MergedAsync();

        merged.Services.Select(s => s.Item.Name).Should().Equal("App A", "App C");
        merged.Problems.Select(p => p.Entry).Should().BeEquivalentTo("services[1] \"App B\"", "services[3] \"app a\"");
        merged.Problems.Should().Contain(p => p.Entry == "services[3] \"app a\"")
            .Which.Reason.Should().Contain("services[0] \"App A\"");
    }

    [Theory]
    [InlineData("""{ "name": "App A" }""")]
    [InlineData("[ {")]
    public async Task UnreadableDocument_StillThrows(string json)
    {
        _app.Write("services.json", json);

        var read = () => Repository().GetAllAsync();

        await read.Should().ThrowAsync<JsonException>();
    }

    private async Task<MergedConfiguration> MergedAsync()
    {
        var settings = new JsonSettingsRepository(_app.FileSystem);
        var service = new MergedConfigurationService(
            settings,
            new ProfileService(settings, new FileProfileReader(), new NoVariables(), _app.FileSystem, new ProfileLoadOptions(), TimeProvider.System),
            Repository(),
            new JsonLogFileRepository(_app.FileSystem),
            new JsonPackagesConfigRepository(_app.FileSystem));
        return await service.GetAsync();
    }

    private sealed class NoVariables : IEnvironmentVariables
    {
        public string? Get(string name) => null;
    }
}
