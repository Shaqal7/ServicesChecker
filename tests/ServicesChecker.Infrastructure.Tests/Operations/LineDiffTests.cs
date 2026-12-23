using FluentAssertions;
using ServicesChecker.Infrastructure.Operations;

namespace ServicesChecker.Infrastructure.Tests.Operations;

public class LineDiffTests
{
    [Fact]
    public void Compute_IdenticalLines_ReturnsNoLines()
    {
        var (lines, truncated) = LineDiff.Compute(["a", "b"], ["a", "b"], 100);

        lines.Should().BeEmpty();
        truncated.Should().BeFalse();
    }

    [Fact]
    public void Compute_ChangedLine_ReturnsHunkWithRemovedAndAddedLine()
    {
        var (lines, _) = LineDiff.Compute(["one", "old", "three"], ["one", "new", "three"], 100);

        lines.Should().Equal("@@ -2,1 +2,1 @@", "-old", "+new");
    }

    [Fact]
    public void Compute_InsertedAndDeletedLines_ReturnsSeparateHunks()
    {
        var (lines, _) = LineDiff.Compute(["a", "gone", "b", "c"], ["a", "b", "c", "added"], 100);

        lines.Should().Equal("@@ -2,1 +1,0 @@", "-gone", "@@ -4,0 +4,1 @@", "+added");
    }

    [Fact]
    public void Compute_MoreLinesThanTheLimit_IsTruncated()
    {
        var installed = Enumerable.Range(0, 50).Select(i => $"old {i}").ToList();
        var package = Enumerable.Range(0, 50).Select(i => $"new {i}").ToList();

        var (lines, truncated) = LineDiff.Compute(installed, package, 10);

        lines.Should().HaveCount(10);
        truncated.Should().BeTrue();
    }

    [Fact]
    public void Compute_LineLongerThanTheLineLimit_IsCutAndMarkedTruncated()
    {
        var (lines, truncated) = LineDiff.Compute(["short"], [new string('x', 50)], 100, 10);

        lines.Should().Equal("@@ -1,1 +1,1 @@", "-short", "+xxxxxxxxx" + LineDiff.CutMarker);
        truncated.Should().BeTrue();
    }

    [Fact]
    public void Compute_EmptyInstalledFile_ReportsEveryLineAsAdded()
    {
        var (lines, _) = LineDiff.Compute([], ["x", "y"], 100);

        lines.Should().Equal("@@ -0,0 +1,2 @@", "+x", "+y");
    }
}
