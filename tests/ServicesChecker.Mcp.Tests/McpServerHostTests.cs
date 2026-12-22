using FluentAssertions;

namespace ServicesChecker.Mcp.Tests;

public class McpServerHostTests
{
    [Theory]
    [InlineData(new[] { "--mcp" }, true)]
    [InlineData(new[] { "--MCP" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "mcp" }, false)]
    [InlineData(new[] { "--other" }, false)]
    public void IsMcpMode_RecognisesOnlyTheMcpSwitch(string[] args, bool expected)
    {
        McpServerHost.IsMcpMode(args).Should().Be(expected);
    }

    [Theory]
    [InlineData("2026.12.16-abc1234+abc1234def", "2026.12.16-abc1234")]
    [InlineData("dev", "dev")]
    [InlineData(null, "dev")]
    public void ServerVersion_IsTheInformationalVersionWithoutBuildMetadata(string? informational, string expected)
    {
        McpServerHost.ServerVersion(informational).Should().Be(expected);
    }
}
