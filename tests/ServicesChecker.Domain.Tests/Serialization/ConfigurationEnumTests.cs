using System.Text.Json;
using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Domain.Tests.Serialization;

public class ConfigurationEnumTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [Fact]
    public void AppSettings_NewFields_DefaultToUnsetAndAutoDocker()
    {
        var settings = new AppSettings();

        settings.ProfilePath.Should().BeNull();
        settings.PackagesRoot.Should().BeNull();
        settings.DockerMode.Should().Be(DockerMode.Auto);
    }

    [Fact]
    public void AppSettings_Serialize_WritesDockerModeAsCamelCaseText()
    {
        var json = JsonSerializer.Serialize(new AppSettings { DockerMode = DockerMode.Disabled }, Options);

        json.Should().Contain("\"dockerMode\":\"disabled\"");
    }

    [Fact]
    public void AppSettings_LegacyJsonWithNumericTheme_LoadsAndKeepsOldFields()
    {
        const string legacy = "{\"theme\":2,\"serviceRefreshIntervalSeconds\":9,\"selectedContainerId\":\"abc\"}";

        var settings = JsonSerializer.Deserialize<AppSettings>(legacy, Options)!;

        settings.Theme.Should().Be(ThemeMode.Dark);
        settings.ServiceRefreshIntervalSeconds.Should().Be(9);
        settings.SelectedContainerId.Should().Be("abc");
        settings.DockerMode.Should().Be(DockerMode.Auto);
    }

    [Theory]
    [InlineData("\"NewestFolder\"", PackagePick.NewestFolder)]
    [InlineData("\"newestfile\"", PackagePick.NewestFile)]
    [InlineData("\"wholeFolder\"", PackagePick.WholeFolder)]
    public void PackagePick_Deserialize_IgnoresCase(string json, PackagePick expected)
    {
        JsonSerializer.Deserialize<PackagePick>(json).Should().Be(expected);
    }

    [Theory]
    [InlineData("\"sideways\"")]
    [InlineData("1")]
    public void PackagePick_Deserialize_RejectsUnknownNameAndNumbers(string json)
    {
        var act = () => JsonSerializer.Deserialize<PackagePick>(json);

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void PackageSource_EffectiveDefaults_FollowPick()
    {
        var folder = new PackageSource { Pick = PackagePick.NewestFolder };
        var file = new PackageSource { Pick = PackagePick.NewestFile };

        folder.EffectivePattern.Should().Be("*");
        folder.EffectiveOrderBy.Should().Be(PackageOrderBy.Created);
        file.EffectivePattern.Should().Be("*.zip");
        file.EffectiveOrderBy.Should().Be(PackageOrderBy.Modified);
        new PackageSource { Pick = PackagePick.NewestFile, Pattern = "x_*.zip", OrderBy = PackageOrderBy.Name }
            .EffectiveOrderBy.Should().Be(PackageOrderBy.Name);
    }
}
