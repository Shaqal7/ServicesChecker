using System.Diagnostics;
using FluentAssertions;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Operations;

public class DirectoryTreeTests : IDisposable
{
    private readonly TempAppDirectory _app = new();

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(_app.Path, "*", new EnumerationOptions
                 {
                     RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint
                 }))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        _app.Dispose();
    }

    [Fact]
    public void TryDelete_TreeWithAJunctionAndReadOnlyFiles_RemovesTheTreeAndLeavesTheLinkedFolderUntouched()
    {
        var outside = Path.Combine(_app.Path, "outside");
        var outsideFile = Path.Combine(outside, "keep.txt");
        Directory.CreateDirectory(outside);
        File.WriteAllText(outsideFile, "keep");
        File.SetAttributes(outsideFile, FileAttributes.ReadOnly);

        var backup = Path.Combine(_app.Path, "_backups", "App A", "20261216-100000");
        var backupFile = Path.Combine(backup, "app.dll");
        Directory.CreateDirectory(backup);
        File.WriteAllText(backupFile, "v1");
        File.SetAttributes(backupFile, FileAttributes.ReadOnly);
        Junction(Path.Combine(backup, "link"), outside);

        var deleted = DirectoryTree.TryDelete(backup, out var error);

        deleted.Should().BeTrue(error);
        Directory.Exists(backup).Should().BeFalse();
        File.ReadAllText(outsideFile).Should().Be("keep");
        File.GetAttributes(outsideFile).Should().HaveFlag(FileAttributes.ReadOnly, "a file behind a link is not the tree's");
    }

    [Fact]
    public void TryDelete_JunctionThatSurvivesTheFirstAttempt_NeverChangesTheFilesItLinksTo()
    {
        var outside = Path.Combine(_app.Path, "outside");
        var outsideFile = Path.Combine(outside, "keep.txt");
        Directory.CreateDirectory(outside);
        File.WriteAllText(outsideFile, "keep");
        File.SetAttributes(outsideFile, FileAttributes.ReadOnly);

        var backup = Path.Combine(_app.Path, "_backups", "App A", "20261216-100000");
        Directory.CreateDirectory(backup);
        var link = Path.Combine(backup, "link");
        Junction(link, outside);
        // A read-only link cannot be removed, so the retry that clears read-only attributes runs while it exists.
        File.SetAttributes(link, File.GetAttributes(link) | FileAttributes.ReadOnly);
        try
        {
            DirectoryTree.TryDelete(backup, out _);

            File.ReadAllText(outsideFile).Should().Be("keep");
            File.GetAttributes(outsideFile).Should().HaveFlag(FileAttributes.ReadOnly, "the retry must not follow the link");
        }
        finally
        {
            // The link itself, without following it; then the folder can be removed.
            var linkInfo = new DirectoryInfo(link);
            if (linkInfo.Exists)
            {
                linkInfo.Attributes &= ~FileAttributes.ReadOnly;
                linkInfo.Delete();
            }
        }
    }

    /// <summary>Creates a directory junction (needs no elevation, unlike a symbolic link).</summary>
    private static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, output);
        File.GetAttributes(link).Should().HaveFlag(FileAttributes.ReparsePoint);
    }
}
