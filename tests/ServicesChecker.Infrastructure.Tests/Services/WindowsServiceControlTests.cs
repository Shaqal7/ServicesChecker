using FluentAssertions;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Infrastructure.Tests.Services;

/// <summary>
/// Service control results that need neither administrator rights nor a test service: a missing service is
/// a result, not an exception. Stopping and starting real services is checked by the acceptance on a machine.
/// </summary>
public class WindowsServiceControlTests
{
    private const string Missing = "ServicesCheckerMissingService_5f0c";
    private readonly WindowsServiceManager _manager = new();

    [Fact]
    public async Task CheckControlAsync_MissingService_ReturnsNotFound()
    {
        var result = await _manager.CheckControlAsync(Missing);

        result.Outcome.Should().Be(ServiceControlOutcome.NotFound);
    }

    [Fact]
    public async Task CheckControlAsync_ExistingService_IsNeverNotFound()
    {
        // The event log service exists on every Windows machine; without administrator rights the answer is
        // AccessDenied, with them Success.
        var result = await _manager.CheckControlAsync("EventLog");

        result.Outcome.Should().BeOneOf(ServiceControlOutcome.Success, ServiceControlOutcome.AccessDenied);
    }

    [Fact]
    public async Task TryStopAsync_MissingService_ReturnsNotFound()
    {
        var result = await _manager.TryStopAsync(Missing, TimeSpan.FromSeconds(1));

        result.Outcome.Should().Be(ServiceControlOutcome.NotFound);
    }

    [Fact]
    public async Task TryStartAsync_MissingService_ReturnsNotFound()
    {
        var result = await _manager.TryStartAsync(Missing, TimeSpan.FromSeconds(1));

        result.Outcome.Should().Be(ServiceControlOutcome.NotFound);
    }
}
