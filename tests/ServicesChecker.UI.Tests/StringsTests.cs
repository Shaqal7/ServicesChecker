using FluentAssertions;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.Tests;

public class StringsTests
{
    [Fact]
    public void EveryStringsProperty_ResolvesToAResourceEntry()
    {
        var properties = typeof(Strings).GetProperties();

        properties.Should().NotBeEmpty();
        foreach (var property in properties)
        {
            var value = (string)property.GetValue(null)!;
            value.Should().NotBeNullOrWhiteSpace();
            value.Should().NotStartWith("[", $"{property.Name} must exist in Strings.resx");
        }
    }
}
