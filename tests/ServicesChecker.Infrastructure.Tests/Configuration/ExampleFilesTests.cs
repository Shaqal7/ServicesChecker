using System.Text.Json;
using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Tests.Configuration;

/// <summary>
/// Keeps the files of <c>docs/examples</c> (copied next to the test assembly) valid: they are read by the real
/// parser and merger, and every property in them must be one the application reads.
/// </summary>
public class ExampleFilesTests
{
    private const string ProfileExample = "profile.example.json";
    private const string PackagesExample = "packages.example.json";
    private const string PackagesRoot = @"D:\Packages";

    private static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", file));

    private static MergedConfiguration Merge(ProfileContent? profile, ProfileContent? local) =>
        ConfigurationMerger.Merge(
            new ProfileLoadResult { State = profile is null ? ProfileState.None : ProfileState.Loaded, Content = profile },
            local?.Services ?? [],
            local?.LogFiles ?? [],
            local?.PackageSources ?? [],
            local?.Deployments ?? [],
            PackagesRoot,
            []);

    [Fact]
    public void ProfileExample_ParsedAndMerged_HasNoProblemsAndFillsEveryList()
    {
        var parsed = ConfigurationParser.ParseProfile(Read(ProfileExample), ProfileExample);

        parsed.FailureReason.Should().BeNull();
        parsed.Problems.Should().BeEmpty();
        var merged = Merge(parsed.Content, null);
        merged.Problems.Should().BeEmpty();
        merged.Services.Select(s => s.Item.Type).Should()
            .Contain([ServiceType.WindowsService, ServiceType.RestEndpoint]);
        merged.LogFiles.Should().NotBeEmpty().And.OnlyContain(l => l.Item.FileName != string.Empty);
        merged.PackageSources.Should().NotBeEmpty();
        merged.Deployments.Should().NotBeEmpty();
    }

    [Fact]
    public void PackagesExample_ParsedAndMerged_HasNoProblems()
    {
        var parsed = ConfigurationParser.ParsePackagesFile(Read(PackagesExample), PackagesExample);

        parsed.FailureReason.Should().BeNull();
        parsed.Problems.Should().BeEmpty();
        var merged = Merge(null, parsed.Content);
        merged.Problems.Should().BeEmpty();
        merged.PackageSources.Should().NotBeEmpty();
        merged.Deployments.Should().NotBeEmpty();
    }

    [Fact]
    public void BothExamples_UsedTogether_HaveNoProblems()
    {
        var profile = ConfigurationParser.ParseProfile(Read(ProfileExample), ProfileExample).Content;
        var local = ConfigurationParser.ParsePackagesFile(Read(PackagesExample), PackagesExample).Content;

        Merge(profile, local).Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ProfileExample)]
    [InlineData(PackagesExample)]
    public void Example_EveryProperty_IsReadByTheApplication(string file)
    {
        using var document = JsonDocument.Parse(Read(file));
        var sections = new Dictionary<string, Type>
        {
            ["services"] = typeof(ServiceInfo),
            ["logFiles"] = typeof(LogFileInfo),
            ["packageSources"] = typeof(PackageSource),
            ["deployments"] = typeof(Deployment)
        };

        foreach (var section in document.RootElement.EnumerateObject())
        {
            if (section.Name == "schemaVersion")
                continue;

            sections.Should().ContainKey(section.Name);
            foreach (var entry in section.Value.EnumerateArray())
                AssertKnownProperties(entry, sections[section.Name]);
        }
    }

    private static void AssertKnownProperties(JsonElement entry, Type type)
    {
        foreach (var property in entry.EnumerateObject())
        {
            var target = type.GetProperties()
                .SingleOrDefault(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name) == property.Name);
            target.Should().NotBeNull($"'{property.Name}' must be a property of {type.Name}");
            if (property.Value.ValueKind == JsonValueKind.Object)
                AssertKnownProperties(property.Value, target!.PropertyType);
        }
    }
}
