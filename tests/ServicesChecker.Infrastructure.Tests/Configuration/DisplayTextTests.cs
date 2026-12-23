using FluentAssertions;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Tests.Configuration;

public class DisplayTextTests
{
    // Built from numbers: an attribute argument cannot carry an unpaired surrogate through the test runner.
    [Theory]
    [InlineData(new[] { 0xDB40, 0xDC41 }, "[U+E0041]")]
    [InlineData(new[] { 0xD800 }, "[U+D800]")]
    [InlineData(new[] { 0xDC00 }, "[U+DC00]")]
    [InlineData(new[] { 0x202E }, "[U+202E]")]
    public void Escape_WritesInvisibleCodePointsAndUnpairedSurrogatesAsCodePoints(int[] units, string shown)
    {
        var value = "a" + new string(units.Select(u => (char)u).ToArray()) + "b";

        DisplayText.Escape(value).Should().Be($"a{shown}b");
    }

    [Fact]
    public void Escape_LeavesAVisibleCharacterOutsideTheBasicPlane()
    {
        var value = "a " + char.ConvertFromUtf32(0x1F600) + " b";

        DisplayText.Escape(value).Should().Be(value);
    }
}
