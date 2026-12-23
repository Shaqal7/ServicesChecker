using System.Text.Json;
using FluentAssertions;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Operations;

public class JsonDeployStateStoreTests : IDisposable
{
    private readonly TempAppDirectory _app = new();

    public void Dispose()
    {
        var state = _app.File(ConfigurationFiles.DeployState);
        if (File.Exists(state))
            File.SetAttributes(state, FileAttributes.Normal);
        _app.Dispose();
    }

    private JsonDeployStateStore CreateStore(TimeSpan? lockTimeout = null) =>
        new(_app.FileSystem, new DeployStateStoreOptions { LockTimeout = lockTimeout ?? TimeSpan.FromSeconds(30) });

    private static DeployState AddSource(DeployState state, string name)
    {
        state.Sources[name] = new SourceState { Identity = $"id-{name}", Version = name };
        return state;
    }

    [Fact]
    public async Task ReadAsync_MissingFile_ReturnsEmptyStateAndStateMissingWarning()
    {
        var result = await CreateStore().ReadAsync();

        result.State.Sources.Should().BeEmpty();
        result.State.Deployments.Should().BeEmpty();
        result.Warnings.Select(w => w.Code).Should().Equal(OperationCodes.StateMissing);
    }

    [Fact]
    public async Task ReadAsync_CorruptedFile_ReturnsEmptyStateAndStateCorruptedWarning()
    {
        _app.Write(ConfigurationFiles.DeployState, "{ \"sources\": [ broken");

        var result = await CreateStore().ReadAsync();

        result.State.Sources.Should().BeEmpty();
        result.Warnings.Should().ContainSingle().Which.Code.Should().Be(OperationCodes.StateCorrupted);
    }

    [Fact]
    public async Task ReadAsync_JsonNull_IsCorrupted()
    {
        _app.Write(ConfigurationFiles.DeployState, "null");

        var result = await CreateStore().ReadAsync();

        result.Warnings.Should().ContainSingle().Which.Code.Should().Be(OperationCodes.StateCorrupted);
    }

    [Fact]
    public async Task UpdateAsync_AfterCorruptedFile_WritesValidStateAndReportsTheWarning()
    {
        _app.Write(ConfigurationFiles.DeployState, "garbage");
        var store = CreateStore();

        var update = await store.UpdateAsync(s => AddSource(s, "App A"));
        var read = await store.ReadAsync();

        update.Saved.Should().BeTrue();
        update.Warnings.Should().ContainSingle().Which.Code.Should().Be(OperationCodes.StateCorrupted);
        read.Warnings.Should().BeEmpty();
        read.State.Sources.Should().ContainKey("App A");
    }

    [Fact]
    public async Task UpdateAsync_RoundTripsEveryField()
    {
        var store = CreateStore();
        var when = new DateTimeOffset(2026, 12, 18, 10, 30, 0, TimeSpan.FromHours(1));

        await store.UpdateAsync(state =>
        {
            state.Sources["Source A"] = new SourceState { Identity = "file|a.zip|10|1", Version = "a", FetchedAt = when };
            state.Deployments["App A"] = new DeploymentState
            {
                DeployedIdentity = "d1",
                DeployedVersion = "1.0",
                DeployedAt = when,
                InstalledIdentity = "d2",
                InstalledVersion = "2.0",
                InstalledSucceeded = false,
                Manifest = ["bin/app.dll", "config/app.json"],
                Backups =
                [
                    new BackupRecord
                    {
                        Directory = "20261218-103000",
                        CreatedAt = when,
                        Status = BackupStatus.Pending,
                        PreviousIdentity = "d1",
                        PreviousVersion = "1.0",
                        PreviousSucceeded = true,
                        PreviousManifest = ["bin/app.dll"]
                    }
                ]
            };
            return state;
        });

        var read = (await store.ReadAsync()).State;

        read.Sources["Source A"].Should().BeEquivalentTo(new SourceState { Identity = "file|a.zip|10|1", Version = "a", FetchedAt = when });
        var deployment = read.Deployments["App A"];
        deployment.DeployedIdentity.Should().Be("d1");
        deployment.InstalledIdentity.Should().Be("d2");
        deployment.InstalledSucceeded.Should().BeFalse();
        deployment.Manifest.Should().Equal("bin/app.dll", "config/app.json");
        deployment.Backups.Should().ContainSingle().Which.Should().BeEquivalentTo(new BackupRecord
        {
            Directory = "20261218-103000",
            CreatedAt = when,
            Status = BackupStatus.Pending,
            PreviousIdentity = "d1",
            PreviousVersion = "1.0",
            PreviousSucceeded = true,
            PreviousManifest = ["bin/app.dll"]
        });
        _app.Read(ConfigurationFiles.DeployState).Should().Contain("\"status\": \"pending\"", "enums are written as camelCase text");
    }

    [Fact]
    public async Task ReadAsync_KeysCompareWithoutCase()
    {
        var store = CreateStore();
        await store.UpdateAsync(s => AddSource(s, "App A"));

        var read = await store.ReadAsync();

        read.State.Sources.Should().ContainKey("APP a");
    }

    [Fact]
    public async Task UpdateAsync_StateCannotBeWritten_ReturnsStateNotSavedWithoutThrowing()
    {
        var store = CreateStore();
        await store.UpdateAsync(s => AddSource(s, "App A"));
        File.SetAttributes(_app.File(ConfigurationFiles.DeployState), FileAttributes.ReadOnly);

        var result = await store.UpdateAsync(s => AddSource(s, "App B"));

        result.Saved.Should().BeFalse();
        result.Error!.Code.Should().Be(OperationCodes.StateNotSaved);
        File.SetAttributes(_app.File(ConfigurationFiles.DeployState), FileAttributes.Normal);
        (await store.ReadAsync()).State.Sources.Keys.Should().Equal("App A");
        Directory.GetFiles(_app.Path, "*.tmp").Should().BeEmpty("the temporary file is removed");
    }

    [Fact]
    public async Task UpdateAsync_ExistingFileCannotBeRead_RefusesToWriteAndKeepsTheFile()
    {
        var store = CreateStore();
        await store.UpdateAsync(s => AddSource(s, "App A"));
        var updateCalled = false;

        // Another program holds the state file without sharing read (it allows delete, so a replace could succeed).
        DeployStateUpdateResult result;
        using (new FileStream(_app.File(ConfigurationFiles.DeployState), FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            result = await store.UpdateAsync(s =>
            {
                updateCalled = true;
                return AddSource(s, "App B");
            });
        }

        updateCalled.Should().BeFalse("a state that could not be read must not be the base of a new state");
        result.Saved.Should().BeFalse();
        result.Error!.Code.Should().Be(OperationCodes.StateNotSaved);
        result.Warnings.Select(w => w.Code).Should().Equal(OperationCodes.StateUnreadable);
        var read = await store.ReadAsync();
        read.Warnings.Should().BeEmpty();
        read.State.Sources.Keys.Should().Equal("App A");
    }

    [Fact]
    public async Task UpdateAsync_StateLockHeldLongerThanTheTimeout_ReturnsStateNotSaved()
    {
        var store = CreateStore(TimeSpan.FromMilliseconds(300));
        var lockPath = Path.Combine(_app.File(ConfigurationFiles.LocksDirectoryName), ConfigurationFiles.DeployStateLockFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);

        using (new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var update = await store.UpdateAsync(s => AddSource(s, "App A"));
            var read = await store.ReadAsync();

            update.Saved.Should().BeFalse();
            update.Error!.Code.Should().Be(OperationCodes.StateNotSaved);
            read.Warnings.Should().ContainSingle().Which.Code.Should().Be(OperationCodes.StateUnreadable);
        }

        (await store.UpdateAsync(s => AddSource(s, "App A"))).Saved.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateAsync_UpdateFunctionThrows_PropagatesAndReleasesTheStateLock()
    {
        var store = CreateStore(TimeSpan.FromSeconds(2));

        var act = () => store.UpdateAsync(_ => throw new InvalidOperationException("bug"));

        await act.Should().ThrowAsync<InvalidOperationException>();
        (await store.UpdateAsync(s => AddSource(s, "App A"))).Saved.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateAsync_ParallelInOneProcess_LosesNoChange()
    {
        var store = CreateStore();
        var otherStore = CreateStore();

        await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
            Task.Run(() => (i % 2 == 0 ? store : otherStore).UpdateAsync(s => AddSource(s, $"item-{i}")))));

        (await store.ReadAsync()).State.Sources.Should().HaveCount(40);
    }

    [Fact]
    public async Task UpdateAsync_ParallelFromTwoProcesses_LosesNoChange()
    {
        const int perProcess = 40;
        using var first = HelperProcess.Start("state-update", _app.Path, "first", perProcess.ToString());
        using var second = HelperProcess.Start("state-update", _app.Path, "second", perProcess.ToString());
        (await first.ReadLineAsync()).Should().Be("READY");
        (await second.ReadLineAsync()).Should().Be("READY");
        var store = CreateStore();

        first.SendLine();
        second.SendLine();
        for (var i = 0; i < perProcess; i++)
            (await store.UpdateAsync(s => AddSource(s, $"test-{i}"))).Saved.Should().BeTrue();

        (await first.ReadLineAsync()).Should().Be("DONE 0");
        (await second.ReadLineAsync()).Should().Be("DONE 0");

        var read = await store.ReadAsync();
        read.Warnings.Should().BeEmpty();
        read.State.Sources.Should().HaveCount(3 * perProcess);
        read.State.Sources.Keys.Should().Contain(["first-0", "first-39", "second-0", "second-39", "test-0", "test-39"]);
    }

    [Fact]
    public async Task UpdateAsync_WhileAnotherProcessKeepsReading_Succeeds()
    {
        var store = CreateStore();
        await store.UpdateAsync(s => AddSource(s, "seed"));
        using var reader = HelperProcess.Start("state-read", _app.Path, "3000");
        (await reader.ReadLineAsync()).Should().Be("READY");

        for (var i = 0; i < 30; i++)
        {
            var result = await store.UpdateAsync(s => AddSource(s, $"item-{i}"));
            result.Saved.Should().BeTrue(result.Error?.ToString());
        }

        var done = await reader.ReadLineAsync();
        done.Should().StartWith("DONE ");
        int.Parse(done["DONE ".Length..]).Should().BePositive();
        (await store.ReadAsync()).State.Sources.Should().HaveCount(31);
    }

    [Fact]
    public async Task UpdateAsync_WritesCamelCaseJson()
    {
        await CreateStore().UpdateAsync(s => AddSource(s, "App A"));

        using var document = JsonDocument.Parse(_app.Read(ConfigurationFiles.DeployState));
        document.RootElement.GetProperty("sources").GetProperty("App A").GetProperty("identity").GetString().Should().Be("id-App A");
    }
}
