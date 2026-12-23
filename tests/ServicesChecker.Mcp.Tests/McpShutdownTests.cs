using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ServicesChecker.Mcp.Tests;

/// <summary>
/// The host of <c>--mcp</c> itself waits for running tool calls on shutdown, independent of whether the MCP library
/// waits for its in-flight requests.
/// </summary>
public class McpShutdownTests
{
    [Fact]
    public void Host_RegistersTheShutdownWaitBeforeTheMcpServer_AndNeverTimesItOut()
    {
        var builder = McpServerHost.CreateBuilder([]);

        var hostedServices = builder.Services
            .Select((descriptor, index) => (descriptor, index))
            .Where(d => d.descriptor.ServiceType == typeof(IHostedService))
            .ToList();
        var shutdownWait = hostedServices.Where(d => d.descriptor.ImplementationType == typeof(McpShutdownService)).ToList();
        var others = hostedServices.Except(shutdownWait).ToList();

        shutdownWait.Should().ContainSingle("the host must wait for running tool calls itself");
        others.Should().NotBeEmpty("the MCP server runs as a hosted service of the same host");
        // Hosted services stop in reverse registration order: the wait is the last one to stop.
        others.Should().OnlyContain(d => d.index > shutdownWait[0].index);

        using var provider = builder.Services.BuildServiceProvider();
        provider.GetRequiredService<IOptions<HostOptions>>().Value.ShutdownTimeout.Should().Be(Timeout.InfiniteTimeSpan);
    }

    [Fact]
    public async Task HostStop_WaitsForTheRunningToolCall_EvenWithoutTheMcpServerWaiting()
    {
        var builder = McpServerHost.CreateBuilder([]);
        // Only the host's own wait is left: the MCP server (and with it the waiting of the library) is not started.
        foreach (var descriptor in builder.Services
                     .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType != typeof(McpShutdownService))
                     .ToList())
            builder.Services.Remove(descriptor);
        using var host = builder.Build();
        await host.StartAsync();
        var tracker = host.Services.GetRequiredService<McpCallTracker>();
        var call = tracker.TryBegin();
        call.Should().NotBeNull();

        var stop = host.StopAsync();
        await Task.Delay(300);

        stop.IsCompleted.Should().BeFalse("a tool call is still running");
        tracker.IsShuttingDown.Should().BeTrue();
        tracker.TryBegin().Should().BeNull("new calls are refused once shutdown began");

        call!.Dispose();
        await stop.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
