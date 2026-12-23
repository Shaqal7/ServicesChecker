using System.IO.Compression;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.DependencyInjection;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Operations;

/// <summary>
/// Package fetch on a real file system in a temporary directory: real archives, real lock files,
/// real deploy state and operation log. Only the merged configuration is a test double.
/// </summary>
public class PackageFetchServiceTests : IDisposable
{
    private static readonly DateTime Jan = new(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Feb = new(2026, 2, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Mar = new(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Apr = new(2026, 4, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly TempAppDirectory _app = new();
    private readonly string _root;
    private readonly string _shares;
    private readonly List<PackageSource> _sources = [];
    private readonly List<string> _junctions = [];
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(1)));
    private readonly FileOperationLock _lock;
    private readonly JsonDeployStateStore _state;
    private string? _packagesRoot;

    public PackageFetchServiceTests()
    {
        _root = Path.Combine(_app.Path, "work");
        _shares = Path.Combine(_app.Path, "share");
        _packagesRoot = _root;
        _lock = new FileOperationLock(_app.FileSystem);
        _state = new JsonDeployStateStore(_app.FileSystem, new DeployStateStoreOptions { LockTimeout = TimeSpan.FromSeconds(30) });
    }

    public void Dispose()
    {
        // A junction left in the tree makes the recursive delete fail: remove the links first.
        foreach (var link in _junctions)
        {
            if (Directory.Exists(link) && File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint))
                Directory.Delete(link);
        }
        foreach (var file in Directory.Exists(_app.Path) ? Directory.GetFiles(_app.Path, "*", SearchOption.AllDirectories) : [])
            File.SetAttributes(file, FileAttributes.Normal);
        _app.Dispose();
    }

    // ---- selection and action -------------------------------------------------------------------

    [Fact]
    public async Task Fetch_NewestFolder_CopiesFolderWithLatestCreationTime()
    {
        var share = Share("appA");
        Folder(share, "build-1", Jan, ("app.txt", "one"));
        Folder(share, "build-2", Mar, ("app.txt", "two"), (@"bin\lib.dll", "lib two"));
        Folder(share, "build-3", Feb, ("app.txt", "three"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, "AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Success, Describe(result));
        result.Version.Should().Be("build-2");
        result.Identity.Should().NotBeNullOrEmpty();
        result.TargetPath.Should().Be(Target("AppA"));
        ReadTarget("AppA").Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["app.txt"] = "two",
            [@"bin\lib.dll"] = "lib two"
        });
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_NewestFolderWithInner_ExtractsMatchingZipFromPickedFolder()
    {
        var share = Share("appA");
        var older = Folder(share, "build-1", Jan);
        Zip(Path.Combine(older, "AppA_1.zip"), Jan, ("app.txt", "one"));
        var newest = Folder(share, "build-2", Mar, ("notes.txt", "not part of the package"));
        Zip(Path.Combine(newest, "AppA_2a.zip"), Jan, ("app.txt", "two a"));
        Zip(Path.Combine(newest, "AppA_2b.zip"), Feb, ("app.txt", "two b"), (@"cfg\app.config", "config"));
        Zip(Path.Combine(newest, "Other.zip"), Apr, ("app.txt", "other"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Extract, "AppA", inner: "AppA_*.zip");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Success, Describe(result));
        result.Version.Should().Be("build-2");
        ReadTarget("AppA").Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["app.txt"] = "two b",
            [@"cfg\app.config"] = "config"
        });
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_NewestFile_ExtractsNewestZipByModificationTime()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "one"));
        Zip(Path.Combine(share, "AppB_2.zip"), Mar, ("app.txt", "two"));
        Zip(Path.Combine(share, "AppB_3.zip"), Feb, ("app.txt", "three"));
        WriteFile(Path.Combine(share, "readme.txt"), "not a zip", Apr);
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");

        var result = await CreateService().FetchAsync("App B");

        result.Report.Status.Should().Be(OperationStatus.Success, Describe(result));
        result.Version.Should().Be("AppB_2");
        ReadTarget("AppB").Should().BeEquivalentTo(new Dictionary<string, string> { ["app.txt"] = "two" });
    }

    [Fact]
    public async Task Fetch_NewestFileWithCopy_CopiesThePickedFileIntoTarget()
    {
        var share = Share("tools");
        WriteFile(Path.Combine(share, "tool-1.msi"), "one", Jan);
        WriteFile(Path.Combine(share, "tool-2.msi"), "two", Feb);
        AddSource("Tool", share, PackagePick.NewestFile, PackageAction.Copy, "Tool", pattern: "*.msi");

        var result = await CreateService().FetchAsync("Tool");

        result.Report.Status.Should().Be(OperationStatus.Success, Describe(result));
        ReadTarget("Tool").Should().BeEquivalentTo(new Dictionary<string, string> { ["tool-2.msi"] = "two" });
    }

    [Fact]
    public async Task Fetch_WholeFolder_CopiesTheWholeDirectory()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        WriteFile(Path.Combine(share, @"sub\b.txt"), "b", Jan);
        AddSource("App B config", share, PackagePick.WholeFolder, PackageAction.Copy, @"configs\AppB");

        var result = await CreateService().FetchAsync("App B config");

        result.Report.Status.Should().Be(OperationStatus.Success, Describe(result));
        result.Identity.Should().BeNull();
        ReadTarget(@"configs\AppB").Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["a.txt"] = "a",
            [@"sub\b.txt"] = "b"
        });
    }

    [Fact]
    public async Task Fetch_OrderByName_PicksTheHighestName()
    {
        var share = Share("appA");
        Folder(share, "v1", Mar, ("v.txt", "1"));
        Folder(share, "v3", Jan, ("v.txt", "3"));
        Folder(share, "v2", Feb, ("v.txt", "2"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, "AppA", orderBy: PackageOrderBy.Name);

        var result = await CreateService().FetchAsync("App A");

        result.Version.Should().Be("v3");
        ReadTarget("AppA")["v.txt"].Should().Be("3");
    }

    [Fact]
    public async Task Fetch_TieOnSortKey_HighestNameWins()
    {
        var share = Share("appA");
        Folder(share, "a", Feb, ("v.txt", "a"));
        Folder(share, "b", Feb, ("v.txt", "b"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, "AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Version.Should().Be("b");
    }

    [Fact]
    public async Task Fetch_HiddenFolder_IsSkipped()
    {
        var share = Share("appA");
        Folder(share, "visible", Jan, ("v.txt", "visible"));
        var hidden = Folder(share, "hidden", Mar, ("v.txt", "hidden"));
        new DirectoryInfo(hidden).Attributes |= FileAttributes.Hidden;
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, "AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Version.Should().Be("visible");
    }

    [Fact]
    public async Task Fetch_PatternOnlyMatchesTopLevelCandidates()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "top"));
        Zip(Path.Combine(share, @"nested\AppB_9.zip"), Apr, ("app.txt", "nested"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");

        var result = await CreateService().FetchAsync("App B");

        result.Version.Should().Be("AppB_1");
    }

    // ---- failures leave the previous result untouched --------------------------------------------

    [Fact]
    public async Task Fetch_SourceUnavailable_FailsWithTheDirectoryAndKeepsPrevious()
    {
        var missing = Path.Combine(_shares, "missing");
        AddSource("App A", missing, PackagePick.NewestFolder, PackageAction.Copy, "AppA");
        SeedPrevious("AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        var error = result.Report.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(PackageFetchCodes.SourceUnavailable);
        error.Arguments[0].Should().Be(missing);
        AssertPreviousUntouched("AppA");
        AssertNoStaging();
        (await _state.ReadAsync()).State.Sources.Should().BeEmpty();
    }

    [Fact]
    public async Task FetchAll_OneSourceUnavailable_OtherSourcesAreFetched()
    {
        AddSource("App A", Path.Combine(_shares, "missing"), PackagePick.NewestFolder, PackageAction.Copy, "AppA");
        var shareB = Share("appB");
        Zip(Path.Combine(shareB, "AppB_1.zip"), Jan, ("app.txt", "b"));
        AddSource("App B", shareB, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        SeedPrevious("AppA");

        var results = await CreateService().FetchAllAsync();

        results.Select(r => (r.Report.Target, r.Report.Status)).Should().Equal(
            ("App A", OperationStatus.Failed),
            ("App B", OperationStatus.Success));
        AssertPreviousUntouched("AppA");
        ReadTarget("AppB")["app.txt"].Should().Be("b");
    }

    [Fact]
    public async Task Fetch_EmptySourceDirectory_FailsWithNoMatchingItemsAndKeepsPrevious()
    {
        var share = Share("appA");
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, "AppA");
        SeedPrevious("AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Should().Be(
            new OperationMessage(PackageFetchCodes.NoMatchingItems, share, "*"));
        AssertPreviousUntouched("AppA");
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_InnerWithoutMatch_FailsWithNoMatchingItemsInPickedFolder()
    {
        var share = Share("appA");
        var folder = Folder(share, "build-1", Jan, ("readme.txt", "no zip here"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Extract, "AppA", inner: "AppA_*.zip");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Errors.Should().ContainSingle().Which.Should().Be(
            new OperationMessage(PackageFetchCodes.NoMatchingItems, folder, "AppA_*.zip"));
    }

    [Fact]
    public async Task Fetch_CorruptedZip_FailsRemovesStagingAndKeepsPrevious()
    {
        var share = Share("appB");
        WriteFile(Path.Combine(share, "AppB_1.zip"), "this is not a zip archive", Jan);
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        SeedPrevious("AppB");

        var result = await CreateService().FetchAsync("App B");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.ArchiveInvalid);
        AssertPreviousUntouched("AppB");
        AssertNoStaging();
    }

    [Theory]
    [InlineData(@"..\evil.txt")]
    [InlineData("../evil.txt")]
    [InlineData(@"sub\..\..\..\evil.txt")]
    [InlineData(@"..\..\..\..\evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("//server/share/evil.txt")]
    [InlineData("good.txt:stream")]
    public async Task Fetch_ZipWithEntryOutsideTarget_IsRejectedWithoutWritingAnything(string entry)
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("good.txt", "good"), (entry, "evil"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        SeedPrevious("AppB");

        var result = await CreateService().FetchAsync("App B");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.ArchiveEntryOutsideTarget);
        Directory.GetFiles(_app.Path, "evil.txt", SearchOption.AllDirectories).Should().BeEmpty();
        Directory.GetFiles(_app.Path, "good.txt", SearchOption.AllDirectories).Should().BeEmpty("the whole archive is rejected");
        AssertPreviousUntouched("AppB");
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_CancelledDuringCopy_KeepsPreviousAndRemovesStaging()
    {
        var share = Share("config");
        for (var i = 0; i < 5; i++)
            WriteFile(Path.Combine(share, $"file{i}.txt"), $"content {i}", Jan);
        AddSource("Config", share, PackagePick.WholeFolder, PackageAction.Copy, "Config");
        SeedPrevious("Config");
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p.Code == PackageFetchCodes.ProgressFile)
                cts.Cancel();
        });

        var result = await CreateService().FetchAsync("Config", progress: progress, cancellationToken: cts.Token);

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.Cancelled);
        AssertPreviousUntouched("Config");
        AssertNoStaging();
        (await _state.ReadAsync()).State.Sources.Should().BeEmpty();
    }

    [Fact]
    public async Task Fetch_TargetFileInUseDuringReplace_FailsAndKeepsPrevious()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "new"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        SeedPrevious("AppB");

        PackageFetchResult result;
        using (new FileStream(Path.Combine(Target("AppB"), "old.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            result = await CreateService().FetchAsync("App B");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.ReplaceFailed);
        AssertPreviousUntouched("AppB");
        AssertNoStaging();

        var retry = await CreateService().FetchAsync("App B");
        retry.Report.Status.Should().Be(OperationStatus.Success, Describe(retry));
        ReadTarget("AppB").Should().BeEquivalentTo(new Dictionary<string, string> { ["app.txt"] = "new" });
    }

    [Fact]
    public async Task Fetch_NewContentCannotBeMovedIntoTarget_MovesPreviousTargetBack()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        WriteFile(Path.Combine(share, "b.txt"), "b", Jan);
        AddSource("Config", share, PackagePick.WholeFolder, PackageAction.Copy, "Config");
        SeedPrevious("Config");
        // A file held open in the prepared content (as an antivirus scanner would) lets the old target be parked
        // but makes moving the new content into its place fail: the old target has to be moved back.
        FileStream? held = null;
        var progress = new SyncProgress(p =>
        {
            if (p.Code != PackageFetchCodes.ProgressFile || held is not null)
                return;
            var copied = Directory.GetFiles(Path.Combine(_root, "_staging"), "*.txt", SearchOption.AllDirectories).FirstOrDefault();
            if (copied is not null)
                held = new FileStream(copied, FileMode.Open, FileAccess.Read, FileShare.Read);
        });

        PackageFetchResult result;
        try
        {
            result = await CreateService().FetchAsync("Config", progress: progress);
        }
        finally
        {
            held?.Dispose();
        }

        held.Should().NotBeNull("the test must hold a prepared file during the replace");
        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.ReplaceFailed, Describe(result));
        AssertPreviousUntouched("Config");
        (await _state.ReadAsync()).State.Sources.Should().BeEmpty();

        var retry = await CreateService().FetchAsync("Config");
        retry.Report.Status.Should().Be(OperationStatus.Success, Describe(retry));
        ReadTarget("Config").Should().BeEquivalentTo(new Dictionary<string, string> { ["a.txt"] = "a", ["b.txt"] = "b" });
        AssertNoStaging();
    }

    // ---- identity: up to date, force, changed folder ---------------------------------------------

    [Fact]
    public async Task Fetch_SameIdentity_IsUpToDateWithoutCopying_AndForceCopiesAgain()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "one"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        var service = CreateService();
        (await service.FetchAsync("App B")).Report.Status.Should().Be(OperationStatus.Success);
        File.WriteAllText(Path.Combine(Target("AppB"), "marker.txt"), "left by the test");

        var again = await service.FetchAsync("App B");

        again.Report.Status.Should().Be(OperationStatus.NoChange);
        again.Report.Steps.Select(s => s.Code).Should().Contain(PackageFetchCodes.StepUpToDate)
            .And.NotContain(PackageFetchCodes.StepExtract);
        again.Version.Should().Be("AppB_1");
        File.Exists(Path.Combine(Target("AppB"), "marker.txt")).Should().BeTrue();

        var forced = await service.FetchAsync("App B", force: true);

        forced.Report.Status.Should().Be(OperationStatus.Success);
        ReadTarget("AppB").Should().BeEquivalentTo(new Dictionary<string, string> { ["app.txt"] = "one" });
    }

    [Fact]
    public async Task Fetch_SameIdentityButTargetMissing_CopiesAgain()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "one"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        var service = CreateService();
        await service.FetchAsync("App B");
        Directory.Delete(Target("AppB"), recursive: true);

        var again = await service.FetchAsync("App B");

        again.Report.Status.Should().Be(OperationStatus.Success);
        ReadTarget("AppB")["app.txt"].Should().Be("one");
    }

    [Fact]
    public async Task Fetch_NewestFolderGainedAFileAfterFetch_IsFetchedAgain()
    {
        var share = Share("appA");
        var folder = Folder(share, "build-1", Jan, ("app.txt", "one"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, "AppA");
        var service = CreateService();
        var first = await service.FetchAsync("App A");
        WriteFile(Path.Combine(folder, "late.txt"), "written later by the build", Feb);

        var again = await service.FetchAsync("App A");

        again.Report.Status.Should().Be(OperationStatus.Success);
        again.Identity.Should().NotBe(first.Identity);
        ReadTarget("AppA").Keys.Should().BeEquivalentTo("app.txt", "late.txt");
    }

    [Fact]
    public async Task Fetch_WholeFolderTwice_IsCopiedBothTimes()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "first", Jan);
        AddSource("Config", share, PackagePick.WholeFolder, PackageAction.Copy, "Config");
        var service = CreateService();
        await service.FetchAsync("Config");
        File.WriteAllText(Path.Combine(share, "a.txt"), "second");

        var again = await service.FetchAsync("Config");

        again.Report.Status.Should().Be(OperationStatus.Success);
        ReadTarget("Config")["a.txt"].Should().Be("second");
    }

    // ---- fetch id: what a deploy confirmation is bound to --------------------------------------------

    [Fact]
    public async Task Fetch_EveryFetchThatReplacesTheTarget_SavesANewFetchId()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "first", Jan);
        AddSource("Config", share, PackagePick.WholeFolder, PackageAction.Copy, "Config");
        var service = CreateService();
        await service.FetchAsync("Config");
        var first = await SourceStateAsync("Config");
        File.WriteAllText(Path.Combine(share, "a.txt"), "second");

        await service.FetchAsync("Config");
        var second = await SourceStateAsync("Config");

        first.FetchId.Should().NotBeNullOrEmpty();
        second.FetchId.Should().NotBeNullOrEmpty().And.NotBe(first.FetchId, "a wholeFolder package has no identity to tell them apart");
    }

    [Fact]
    public async Task Fetch_UpToDate_KeepsTheFetchId_AndForceSavesANewOne()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "one"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        var service = CreateService();
        await service.FetchAsync("App B");
        var fetched = (await SourceStateAsync("App B")).FetchId;

        (await service.FetchAsync("App B")).Report.Status.Should().Be(OperationStatus.NoChange);
        (await SourceStateAsync("App B")).FetchId.Should().Be(fetched);

        (await service.FetchAsync("App B", force: true)).Report.Status.Should().Be(OperationStatus.Success);
        (await SourceStateAsync("App B")).FetchId.Should().NotBe(fetched, "a forced fetch may bring other bytes under the same identity");
    }

    [Fact]
    public async Task Fetch_SameIdentityButNoFetchIdInTheState_FetchesAgain()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "one"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        var service = CreateService();
        var first = await service.FetchAsync("App B");
        // A state without a fetch id does not describe the target (saved before fetch ids, or by an unfinished fetch).
        await _state.UpdateAsync(state =>
        {
            state.Sources["App B"] = new SourceState { Identity = first.Identity, Version = "AppB_1" };
            return state;
        });

        var again = await service.FetchAsync("App B");

        again.Report.Status.Should().Be(OperationStatus.Success, Describe(again));
        (await SourceStateAsync("App B")).FetchId.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Fetch_StateCannotBeSavedBeforeTheReplace_FailsAndKeepsPreviousAndItsState()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "one"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        await CreateService().FetchAsync("App B");
        var before = await SourceStateAsync("App B");
        Zip(Path.Combine(share, "AppB_2.zip"), Feb, ("app.txt", "two"));
        var failing = new FailingStateStore(_state) { FailNextUpdate = true };

        var result = await CreateService(failing).FetchAsync("App B");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(OperationCodes.StateNotSaved);
        ReadTarget("AppB").Should().BeEquivalentTo(new Dictionary<string, string> { ["app.txt"] = "one" });
        (await SourceStateAsync("App B")).Should().BeEquivalentTo(before);
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_ReplaceFails_KeepsTheStateOfThePreviousFetch()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_1.zip"), Jan, ("app.txt", "one"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        await CreateService().FetchAsync("App B");
        var before = await SourceStateAsync("App B");
        Zip(Path.Combine(share, "AppB_2.zip"), Feb, ("app.txt", "two"));

        PackageFetchResult result;
        using (new FileStream(Path.Combine(Target("AppB"), "app.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            result = await CreateService().FetchAsync("App B");

        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.ReplaceFailed);
        ReadTarget("AppB").Should().BeEquivalentTo(new Dictionary<string, string> { ["app.txt"] = "one" });
        (await SourceStateAsync("App B")).Should().BeEquivalentTo(before, "the previous package is still the fetched one");
    }

    // ---- blocked operations ----------------------------------------------------------------------

    [Theory]
    [InlineData(@"..\outside")]
    [InlineData(@"sub\..\..\outside")]
    [InlineData("_staging")]
    [InlineData(@"_backups\AppA")]
    [InlineData("")]
    [InlineData(@"\outside")]
    [InlineData("C:outside")]
    public async Task Fetch_TargetNotStrictlyUnderWorkingFolder_FailsWithoutChanges(string target) =>
        await AssertTargetRejectedAsync(target);

    [Fact]
    public async Task Fetch_AbsoluteTarget_FailsWithoutChanges() =>
        await AssertTargetRejectedAsync(Path.Combine(_app.Path, "outside"));

    private async Task AssertTargetRejectedAsync(string target)
    {
        var share = Share("appA");
        Folder(share, "build-1", Jan, ("app.txt", "one"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, target);

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Should().Be(
            new OperationMessage(PackageFetchCodes.TargetOutsideRoot, target));
        Directory.Exists(Path.Combine(_app.Path, "outside")).Should().BeFalse();
        Directory.GetFiles(_app.Path, "app.txt", SearchOption.AllDirectories)
            .Should().OnlyContain(f => f.StartsWith(_shares, StringComparison.OrdinalIgnoreCase));
        (await _state.ReadAsync()).State.Sources.Should().BeEmpty();
    }

    [Fact]
    public async Task Fetch_TargetBelowAJunctionInWorkingFolder_FailsWithoutWritingThroughIt()
    {
        var outside = Path.Combine(_app.Path, "outside");
        Directory.CreateDirectory(outside);
        Junction(Path.Combine(_root, "sub"), outside);
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("App A", share, PackagePick.WholeFolder, PackageAction.Copy, @"sub\AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Should().Be(
            new OperationMessage(PackageFetchCodes.TargetOutsideRoot, @"sub\AppA"));
        Directory.GetFileSystemEntries(outside).Should().BeEmpty("nothing may be written outside the working folder");
        (await _state.ReadAsync()).State.Sources.Should().BeEmpty();
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_JunctionCreatedAbovePathOfTargetDuringFetch_FailsBeforeTheReplace()
    {
        var outside = Path.Combine(_app.Path, "outside");
        Directory.CreateDirectory(outside);
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("App A", share, PackagePick.WholeFolder, PackageAction.Copy, @"sub\AppA");
        var progress = new SyncProgress(p =>
        {
            if (p.Code == PackageFetchCodes.ProgressFile && !Directory.Exists(Path.Combine(_root, "sub")))
                Junction(Path.Combine(_root, "sub"), outside);
        });

        var result = await CreateService().FetchAsync("App A", progress: progress);

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.TargetOutsideRoot, Describe(result));
        Directory.GetFileSystemEntries(outside).Should().BeEmpty("nothing may be written outside the working folder");
        (await _state.ReadAsync()).State.Sources.Should().BeEmpty();
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_TargetIsAJunction_ReplacesTheLinkWithoutDeletingWhatItPointsTo()
    {
        var linked = Path.Combine(_app.Path, "linked");
        WriteFile(Path.Combine(linked, "keep.txt"), "keep", Jan);
        Junction(Path.Combine(_root, "AppA"), linked);
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("App A", share, PackagePick.WholeFolder, PackageAction.Copy, "AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Success, Describe(result));
        ReadTarget("AppA").Should().BeEquivalentTo(new Dictionary<string, string> { ["a.txt"] = "a" });
        File.GetAttributes(Target("AppA")).Should().NotHaveFlag(FileAttributes.ReparsePoint);
        File.ReadAllText(Path.Combine(linked, "keep.txt")).Should().Be("keep");
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_PackagesRootNotSet_FailsWithoutChanges()
    {
        _packagesRoot = null;
        var share = Share("appA");
        Folder(share, "build-1", Jan, ("app.txt", "one"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, "AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.PackagesRootNotSet);
        Directory.Exists(_root).Should().BeFalse();
    }

    [Fact]
    public async Task Fetch_PackagesRootCannotBeCreated_FailsWithTheFolder()
    {
        var blocker = Path.Combine(_app.Path, "file-not-folder");
        File.WriteAllText(blocker, "a file where the working folder should be");
        _packagesRoot = Path.Combine(blocker, "work");
        var share = Share("appA");
        Folder(share, "build-1", Jan, ("app.txt", "one"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Copy, "AppA");

        var result = await CreateService().FetchAsync("App A");

        var error = result.Report.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(PackageFetchCodes.PackagesRootUnavailable);
        error.Arguments[0].Should().Be(_packagesRoot);
    }

    [Fact]
    public async Task Fetch_UnknownSource_FailsWithSourceNotFound()
    {
        var result = await CreateService().FetchAsync("Nope");

        result.Report.Status.Should().Be(OperationStatus.Failed);
        result.Report.Errors.Should().ContainSingle().Which.Should().Be(
            new OperationMessage(PackageFetchCodes.SourceNotFound, "Nope"));
    }

    [Fact]
    public async Task Fetch_ExtractOfAFolderWithoutInner_FailsAsInvalidSource()
    {
        var share = Share("appA");
        Folder(share, "build-1", Jan, ("app.txt", "one"));
        AddSource("App A", share, PackagePick.NewestFolder, PackageAction.Extract, "AppA");
        SeedPrevious("AppA");

        var result = await CreateService().FetchAsync("App A");

        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.InvalidSource);
        AssertPreviousUntouched("AppA");
    }

    // ---- locks -----------------------------------------------------------------------------------

    [Fact]
    public async Task Fetch_SameSourceInParallel_SecondIsOperationInProgress()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("Config", share, PackagePick.WholeFolder, PackageAction.Copy, "Config");
        var service = CreateService();
        using var copying = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var blocking = new SyncProgress(p =>
        {
            if (p.Code == PackageFetchCodes.StepCopy)
            {
                copying.Set();
                release.Wait(TimeSpan.FromSeconds(30));
            }
        });

        var first = service.FetchAsync("Config", progress: blocking);
        copying.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
        var second = await service.FetchAsync("config");
        release.Set();
        var firstResult = await first;

        second.Report.Status.Should().Be(OperationStatus.Failed);
        second.Report.Errors.Should().ContainSingle().Which.Should().Be(
            new OperationMessage(OperationCodes.OperationInProgress, "Config"));
        second.Report.Target.Should().Be("Config", "reports name the source as configured");
        firstResult.Report.Status.Should().Be(OperationStatus.Success, Describe(firstResult));
    }

    [Fact]
    public async Task Fetch_SourceLockedByAnotherProcess_IsOperationInProgress_ThenWorksAfterRelease()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("App A", share, PackagePick.WholeFolder, PackageAction.Copy, "AppA");
        SeedPrevious("AppA");
        using var helper = HelperProcess.Start("lock", _app.Path, "source", "App A");
        (await helper.ReadLineAsync()).Should().Be("ACQUIRED");

        var busy = await CreateService().FetchAsync("App A");

        busy.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(OperationCodes.OperationInProgress);
        AssertPreviousUntouched("AppA");

        helper.SendLine();
        (await helper.ReadLineAsync()).Should().Be("RELEASED");
        (await CreateService().FetchAsync("App A")).Report.Status.Should().Be(OperationStatus.Success);
    }

    [Fact]
    public async Task FetchUnderLock_WithTheSourceLockHeldByTheCaller_Fetches()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("App A", share, PackagePick.WholeFolder, PackageAction.Copy, "AppA");
        using var held = _lock.TryAcquire(OperationScope.Deployment("App A"), OperationScope.Source("App A")).Handle!;

        var result = await CreateService().FetchUnderLockAsync("app a", held);

        result.Report.Status.Should().Be(OperationStatus.Success, Describe(result));
        held.IsReleased.Should().BeFalse("the caller keeps its lock");
        _lock.TryAcquire(OperationScope.Source("App A")).Acquired.Should().BeFalse();
    }

    [Fact]
    public async Task FetchUnderLock_HandleWithoutTheSource_Throws()
    {
        AddSource("App A", Share("config"), PackagePick.WholeFolder, PackageAction.Copy, "AppA");
        using var held = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle!;

        var act = () => CreateService().FetchUnderLockAsync("App A", held);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Fetch_ReleasesTheLockAfterAFailure()
    {
        AddSource("App A", Path.Combine(_shares, "missing"), PackagePick.NewestFolder, PackageAction.Copy, "AppA");

        await CreateService().FetchAsync("App A");

        using var handle = _lock.TryAcquire(OperationScope.Source("App A")).Handle;
        handle.Should().NotBeNull();
    }

    // ---- state, log, staging housekeeping ------------------------------------------------------

    [Fact]
    public async Task Fetch_Success_SavesIdentityAndVersion_ReadBackByGetFetched()
    {
        var share = Share("appB");
        Zip(Path.Combine(share, "AppB_7.zip"), Jan, ("app.txt", "seven"));
        AddSource("App B", share, PackagePick.NewestFile, PackageAction.Extract, "AppB");
        var service = CreateService();
        (await service.GetFetchedAsync("App B"))!.FetchedAt.Should().BeNull();

        var result = await service.FetchAsync("App B");
        var fetched = await service.GetFetchedAsync("app b");

        fetched.Should().NotBeNull();
        fetched!.Identity.Should().Be(result.Identity);
        fetched.Version.Should().Be("AppB_7");
        fetched.FetchedAt.Should().Be(_time.Now);
        fetched.FolderPath.Should().Be(Target("AppB"));
        fetched.FolderExists.Should().BeTrue();
        (await service.GetFetchedAsync("Unknown")).Should().BeNull();
    }

    [Fact]
    public async Task Fetch_AppendsTheReportToTheOperationLog()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("App A", share, PackagePick.WholeFolder, PackageAction.Copy, "AppA");

        await CreateService().FetchAsync("App A");

        var log = Path.Combine(_app.Path, ConfigurationFiles.LogsDirectoryName, "operations-20261218.log");
        File.ReadAllText(log).Should().Contain("\"operation\":\"fetch\"").And.Contain("\"target\":\"App A\"");
    }

    [Fact]
    public async Task Fetch_OrphanStagingOfTheSameSource_IsRemovedAtStart()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("App A", share, PackagePick.WholeFolder, PackageAction.Copy, "AppA");
        var orphan = Path.Combine(_root, "_staging", PackageFetchService.StagingDirectoryName("App A"));
        WriteFile(Path.Combine(orphan, @"crashed-run\content\half.txt"), "left by a crashed run", Jan);

        var result = await CreateService().FetchAsync("App A");

        result.Report.Status.Should().Be(OperationStatus.Success, Describe(result));
        ReadTarget("AppA").Keys.Should().BeEquivalentTo("a.txt");
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_PreviousTargetLeftInStagingByACrash_IsMovedBackBeforeTheFetch()
    {
        AddSource("App A", Share("empty"), PackagePick.NewestFolder, PackageAction.Copy, "AppA");
        var orphan = Path.Combine(_root, "_staging", PackageFetchService.StagingDirectoryName("App A"));
        // A crash between "move the old target to previous" and "move the new content to the target".
        WriteFile(Path.Combine(orphan, @"crashed-run\previous\old.txt"), "previous", Jan);
        WriteFile(Path.Combine(orphan, @"crashed-run\content\new.txt"), "new", Jan);

        var result = await CreateService().FetchAsync("App A");

        result.Report.Errors.Should().ContainSingle().Which.Code.Should().Be(PackageFetchCodes.NoMatchingItems);
        AssertPreviousUntouched("AppA");
        AssertNoStaging();
    }

    [Fact]
    public async Task Fetch_OrphanStagingOfAnotherSource_IsRemovedOnlyWhenItsLockIsFree()
    {
        var share = Share("config");
        WriteFile(Path.Combine(share, "a.txt"), "a", Jan);
        AddSource("App A", share, PackagePick.WholeFolder, PackageAction.Copy, "AppA");
        var foreign = Path.Combine(_root, "_staging", PackageFetchService.StagingDirectoryName("Removed source"));
        WriteFile(Path.Combine(foreign, @"content\x.txt"), "x", Jan);
        var unrelated = Path.Combine(_root, "_staging", "not-a-staging-directory");
        Directory.CreateDirectory(unrelated);

        using (var held = _lock.TryAcquire(OperationScope.Source("Removed source")).Handle!)
        {
            await CreateService().FetchAsync("App A", force: true);
            Directory.Exists(foreign).Should().BeTrue("a running operation may still use it");
        }

        await CreateService().FetchAsync("App A", force: true);

        Directory.Exists(foreign).Should().BeFalse();
        Directory.Exists(unrelated).Should().BeTrue("only directories named like staging directories are touched");
    }

    [Fact]
    public async Task FetchAll_ReportsProgressForEachSource()
    {
        var shareA = Share("a");
        WriteFile(Path.Combine(shareA, "a.txt"), "a", Jan);
        var shareB = Share("b");
        WriteFile(Path.Combine(shareB, "b.txt"), "b", Jan);
        AddSource("App A", shareA, PackagePick.WholeFolder, PackageAction.Copy, "AppA");
        AddSource("App B", shareB, PackagePick.WholeFolder, PackageAction.Copy, "AppB");
        var events = new List<OperationProgress>();

        await CreateService().FetchAllAsync(progress: new SyncProgress(events.Add));

        events.Where(e => e.Code == PackageFetchCodes.StepReplace).Select(e => e.Target)
            .Should().Equal("App A", "App B");
    }

    [Fact]
    public async Task FetchAll_Cancelled_StopsAfterTheCurrentSource()
    {
        var shareA = Share("a");
        WriteFile(Path.Combine(shareA, "a.txt"), "a", Jan);
        var shareB = Share("b");
        WriteFile(Path.Combine(shareB, "b.txt"), "b", Jan);
        AddSource("App A", shareA, PackagePick.WholeFolder, PackageAction.Copy, "AppA");
        AddSource("App B", shareB, PackagePick.WholeFolder, PackageAction.Copy, "AppB");
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p.Code == PackageFetchCodes.StepCopy)
                cts.Cancel();
        });

        var results = await CreateService().FetchAllAsync(progress: progress, cancellationToken: cts.Token);

        results.Should().ContainSingle().Which.Report.Errors.Should().ContainSingle()
            .Which.Code.Should().Be(PackageFetchCodes.Cancelled);
        Directory.Exists(Target("AppB")).Should().BeFalse();
    }

    [Fact]
    public void AddInfrastructure_RegistersPackageFetchServiceAsSingleton()
    {
        using var provider = new ServiceCollection().AddInfrastructure().BuildServiceProvider();

        provider.GetRequiredService<IPackageFetchService>().Should().BeOfType<PackageFetchService>()
            .And.BeSameAs(provider.GetRequiredService<IPackageFetchService>());
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private PackageFetchService CreateService(IDeployStateStore? state = null)
    {
        var configuration = new Mock<IMergedConfigurationService>();
        configuration
            .Setup(c => c.GetAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MergedConfiguration
            {
                PackageSources = _sources.Select(s => new ConfigItem<PackageSource>(s, ItemOrigin.Local)).ToList(),
                PackagesRoot = _packagesRoot
            });
        return new PackageFetchService(
            configuration.Object, _lock, state ?? _state, new FileOperationLog(_app.FileSystem, _time), _app.FileSystem, _time);
    }

    private async Task<SourceState> SourceStateAsync(string source) => (await _state.ReadAsync()).State.Sources[source];

    private void AddSource(
        string name, string source, PackagePick pick, PackageAction action, string target,
        string? pattern = null, string? inner = null, PackageOrderBy? orderBy = null) =>
        _sources.Add(new PackageSource
        {
            Name = name,
            Source = source,
            Pick = pick,
            Action = action,
            Target = target,
            Pattern = pattern,
            Inner = inner,
            OrderBy = orderBy
        });

    private string Share(string name)
    {
        var path = Path.Combine(_shares, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string Folder(string parent, string name, DateTime createdUtc, params (string Path, string Content)[] files)
    {
        var path = Path.Combine(parent, name);
        Directory.CreateDirectory(path);
        foreach (var (file, content) in files)
            WriteFile(Path.Combine(path, file), content, createdUtc);
        Directory.SetCreationTimeUtc(path, createdUtc);
        Directory.SetLastWriteTimeUtc(path, createdUtc);
        return path;
    }

    private static void WriteFile(string path, string content, DateTime modifiedUtc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, modifiedUtc);
    }

    private static void Zip(string path, DateTime modifiedUtc, params (string Name, string Content)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        File.SetLastWriteTimeUtc(path, modifiedUtc);
    }

    /// <summary>Creates a directory junction (needs no elevation, unlike a symbolic link).</summary>
    private void Junction(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, output);
        File.GetAttributes(link).Should().HaveFlag(FileAttributes.ReparsePoint);
        _junctions.Add(link);
    }

    private string Target(string target) => Path.Combine(_root, target);

    private void SeedPrevious(string target) => WriteFile(Path.Combine(Target(target), "old.txt"), "previous", Jan);

    private void AssertPreviousUntouched(string target) =>
        ReadTarget(target).Should().BeEquivalentTo(new Dictionary<string, string> { ["old.txt"] = "previous" });

    private Dictionary<string, string> ReadTarget(string target)
    {
        var root = Target(target);
        Directory.Exists(root).Should().BeTrue($"target {target} should exist");
        return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f), File.ReadAllText);
    }

    private void AssertNoStaging()
    {
        var staging = Path.Combine(_root, "_staging");
        if (Directory.Exists(staging))
            Directory.GetFileSystemEntries(staging).Should().BeEmpty("staging is always cleaned up");
    }

    private static string Describe(PackageFetchResult result) =>
        string.Join("; ", result.Report.Errors.Concat(result.Report.Warnings));

    private sealed class SyncProgress(Action<OperationProgress> handler) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => handler(value);
    }

    /// <summary>The real state store, except that the next write fails (as with the state file held elsewhere) while armed.</summary>
    private sealed class FailingStateStore(IDeployStateStore inner) : IDeployStateStore
    {
        public bool FailNextUpdate { get; set; }

        public Task<DeployStateReadResult> ReadAsync(CancellationToken cancellationToken = default) => inner.ReadAsync(cancellationToken);

        public async Task<DeployStateUpdateResult> UpdateAsync(
            Func<DeployState, DeployState> update, CancellationToken cancellationToken = default)
        {
            if (!FailNextUpdate)
                return await inner.UpdateAsync(update, cancellationToken);

            FailNextUpdate = false;
            var current = (await inner.ReadAsync(cancellationToken)).State;
            return new DeployStateUpdateResult(false, current, [], new OperationMessage(OperationCodes.StateNotSaved, "locked"));
        }
    }
}
