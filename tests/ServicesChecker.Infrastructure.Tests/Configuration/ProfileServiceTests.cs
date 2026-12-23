using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Configuration;

public class ProfileServiceTests : IDisposable
{
    private const string ProfileA = """{ "services": [ { "name": "Svc A" } ] }""";

    private readonly TempAppDirectory _app = new();
    private readonly Dictionary<string, string> _remote = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unreachable = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _env = new();
    private readonly AppSettings _settings = new();
    private TimeSpan _delay = TimeSpan.Zero;
    private TimeSpan _timeout = TimeSpan.FromSeconds(10);
    private TaskCompletionSource<string>? _blockedRead;

    private static readonly string PathA = Path.Combine(Path.GetTempPath(), "share", "profile-a.json");
    private static readonly string PathB = Path.Combine(Path.GetTempPath(), "share", "profile-b.json");

    public void Dispose() => _app.Dispose();

    private ProfileService CreateService(TimeProvider? timeProvider = null)
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(s => s.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _settings);

        var reader = new Mock<IProfileReader>();
        reader.Setup(r => r.ReadAllTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>(async (path, _) =>
            {
                if (_blockedRead is not null)
                    return await _blockedRead.Task; // deliberately ignores the token, like a blocked SMB open
                if (_delay > TimeSpan.Zero)
                    await Task.Delay(_delay); // deliberately ignores the token, like a blocked SMB open
                if (_unreachable.Contains(path) || !_remote.ContainsKey(path))
                    throw new IOException("The network path was not found.");
                return _remote[path];
            });

        var env = new Mock<IEnvironmentVariables>();
        env.Setup(e => e.Get(It.IsAny<string>())).Returns<string>(n => _env.GetValueOrDefault(n));

        return new ProfileService(settings.Object, reader.Object, env.Object, _app.FileSystem,
            new ProfileLoadOptions { LoadTimeout = _timeout }, timeProvider ?? TimeProvider.System);
    }

    [Fact]
    public async Task LoadAsync_NoPathConfigured_ReturnsNone()
    {
        var result = await CreateService().LoadAsync();

        result.State.Should().Be(ProfileState.None);
        result.Content.Should().BeNull();
    }

    [Fact]
    public async Task LoadAsync_PathInSettings_LoadsAndWritesCache()
    {
        _settings.ProfilePath = PathA;
        _remote[PathA] = ProfileA;

        var result = await CreateService().LoadAsync();

        result.State.Should().Be(ProfileState.Loaded);
        result.Path.Should().Be(PathA);
        result.PathFromEnvironment.Should().BeFalse();
        result.Content!.Services.Should().ContainSingle();
        File.Exists(_app.File(ConfigurationFiles.ProfileCache)).Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_EnvironmentVariableWinsOverSettingsField()
    {
        _settings.ProfilePath = PathA;
        _env[ConfigurationFiles.ProfileEnvironmentVariable] = PathB;
        _remote[PathA] = """{ "services": [ { "name": "From Field" } ] }""";
        _remote[PathB] = """{ "services": [ { "name": "From Variable" } ] }""";

        var result = await CreateService().LoadAsync();

        result.Path.Should().Be(PathB);
        result.PathFromEnvironment.Should().BeTrue();
        result.Content!.Services.Single().Name.Should().Be("From Variable");
    }

    [Fact]
    public async Task LoadAsync_BlankEnvironmentVariable_FallsBackToSettings()
    {
        _settings.ProfilePath = PathA;
        _env[ConfigurationFiles.ProfileEnvironmentVariable] = "   ";
        _remote[PathA] = ProfileA;

        var result = await CreateService().LoadAsync();

        result.Path.Should().Be(PathA);
        result.PathFromEnvironment.Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_RelativePath_IsTreatedAsUnsetWithProblem()
    {
        _settings.ProfilePath = @"profiles\team.json";

        var result = await CreateService().LoadAsync();

        result.State.Should().Be(ProfileState.None);
        result.Problems.Should().ContainSingle().Which.Reason.Should().Contain("absolute");
    }

    [Fact]
    public async Task LoadAsync_ShareUnavailableWithCache_ReturnsCachedWithTimeAndElements()
    {
        _settings.ProfilePath = PathA;
        _remote[PathA] = ProfileA;
        var service = CreateService();
        await service.LoadAsync();
        _remote.Clear();

        var result = await service.LoadAsync();

        result.State.Should().Be(ProfileState.Cached);
        result.CachedAtUtc.Should().NotBeNull();
        result.CachedAtUtc!.Value.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        result.Reason.Should().Contain("network path");
        result.Content!.Services.Single().Name.Should().Be("Svc A");
    }

    [Fact]
    public async Task LoadAsync_ShareUnavailableWithoutCache_ReturnsUnavailableWithReason()
    {
        _settings.ProfilePath = PathA;

        var result = await CreateService().LoadAsync();

        result.State.Should().Be(ProfileState.Unavailable);
        result.Content.Should().BeNull();
        result.Reason.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task LoadAsync_BrokenProfile_DoesNotOverwriteCacheAndUsesIt()
    {
        _settings.ProfilePath = PathA;
        _remote[PathA] = ProfileA;
        var service = CreateService();
        await service.LoadAsync();
        var cacheBefore = _app.Read(ConfigurationFiles.ProfileCache);
        _remote[PathA] = "{ broken";

        var result = await service.LoadAsync();

        result.State.Should().Be(ProfileState.Cached);
        result.Reason.Should().Contain("JSON");
        _app.Read(ConfigurationFiles.ProfileCache).Should().Be(cacheBefore);
    }

    [Fact]
    public async Task LoadAsync_NewerSchemaVersion_IsRejectedWithUpdateHintAndCacheKept()
    {
        _settings.ProfilePath = PathA;
        _remote[PathA] = ProfileA;
        var service = CreateService();
        await service.LoadAsync();
        var cacheBefore = _app.Read(ConfigurationFiles.ProfileCache);
        _remote[PathA] = """{ "schemaVersion": 99, "services": [ { "name": "Future" } ] }""";

        var result = await service.LoadAsync();

        result.State.Should().Be(ProfileState.Cached);
        result.Reason.Should().Contain("update the application");
        result.Content!.Services.Single().Name.Should().Be("Svc A");
        _app.Read(ConfigurationFiles.ProfileCache).Should().Be(cacheBefore);
    }

    [Fact]
    public async Task LoadAsync_NewerSchemaWithoutCache_IsUnavailableWithReason()
    {
        _settings.ProfilePath = PathA;
        _remote[PathA] = """{ "schemaVersion": 99 }""";

        var result = await CreateService().LoadAsync();

        result.State.Should().Be(ProfileState.Unavailable);
        result.Reason.Should().Contain("update the application");
    }

    [Fact]
    public async Task LoadAsync_CacheFromDifferentPath_IsIgnored()
    {
        _settings.ProfilePath = PathA;
        _remote[PathA] = ProfileA;
        await CreateService().LoadAsync();
        _settings.ProfilePath = PathB;

        var result = await CreateService().LoadAsync();

        result.State.Should().Be(ProfileState.Unavailable);
        result.Content.Should().BeNull();
    }

    [Fact]
    public async Task LoadAsync_CorruptCacheAndUnavailableProfile_IsUnavailable()
    {
        _settings.ProfilePath = PathA;
        _app.Write(ConfigurationFiles.ProfileCache, "{ corrupt");

        var result = await CreateService().LoadAsync();

        result.State.Should().Be(ProfileState.Unavailable);
    }

    [Fact]
    public async Task LoadAsync_SlowShare_EndsAsUnavailableInsteadOfHanging()
    {
        _settings.ProfilePath = PathA;
        _blockedRead = new TaskCompletionSource<string>();
        // Longer than the hang guard below, so only the injected clock can end the load in time.
        _timeout = TimeSpan.FromMinutes(5);
        var clock = new FakeTimeProvider();

        var load = CreateService(clock).LoadAsync();
        clock.Advance(_timeout - TimeSpan.FromTicks(1));
        load.IsCompleted.Should().BeFalse();
        clock.Advance(TimeSpan.FromTicks(1));
        // Guard against a hang only; the outcome does not depend on how fast the load finishes.
        var result = await load.WaitAsync(TimeSpan.FromSeconds(30));

        result.State.Should().Be(ProfileState.Unavailable);
        result.Reason.Should().Contain("timed out");
        _blockedRead.Task.IsCompleted.Should().BeFalse();
        _blockedRead.SetResult(ProfileA);
    }

    [Fact]
    public async Task LoadAsync_Cancelled_Throws()
    {
        _settings.ProfilePath = PathA;
        _remote[PathA] = ProfileA;
        _delay = TimeSpan.FromSeconds(5);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var act = () => CreateService().LoadAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task LoadAsync_ProfileWithInvalidEntry_LoadsRestAndReportsProblemWithProfilePath()
    {
        _settings.ProfilePath = PathA;
        _remote[PathA] = """{ "services": [ { "name": "Ok" }, { "name": "" } ] }""";

        var result = await CreateService().LoadAsync();

        result.State.Should().Be(ProfileState.Loaded);
        result.Content!.Services.Should().ContainSingle();
        result.Problems.Should().ContainSingle().Which.File.Should().Be(PathA);
    }
}
