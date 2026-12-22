using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Infrastructure.Operations;

namespace ServicesChecker.Mcp.Tests.TestSupport;

/// <summary>
/// <see cref="McpToolService"/> over test doubles: a configuration set up by the test, loose mocks for the services
/// (verified explicitly, so an unexpected call fails the test instead of becoming a tool error), the real file
/// lock in a temporary directory and an in-memory operation log.
/// </summary>
internal sealed class ToolHarness : IDisposable
{
    public ToolHarness()
    {
        Locks = new FileOperationLock(App.FileSystem);
        Log = Recorded;
    }

    public TempDirectory App { get; } = new();
    public StubMergedConfiguration Configuration { get; } = new();
    public Mock<IPackageFetchService> Fetch { get; } = new();
    public Mock<IDeploymentService> Deployments { get; } = new();
    public Mock<IWindowsServiceManager> Services { get; } = new();
    public Mock<IRestEndpointChecker> Endpoints { get; } = new();
    public IOperationLock Locks { get; }
    public RecordingOperationLog Recorded { get; } = new();
    public IOperationLog Log { get; set; }
    public McpCallTracker Tracker { get; } = new();
    public McpToolOptions Options { get; } = new() { ServiceControlTimeout = TimeSpan.FromSeconds(5) };

    public McpToolService CreateService() => new(
        Configuration, Fetch.Object, Deployments.Object, Services.Object, Endpoints.Object,
        Locks, Log, Tracker, TimeProvider.System, Options);

    public void VerifyNoOperationCalls()
    {
        Fetch.VerifyNoOtherCalls();
        Deployments.VerifyNoOtherCalls();
        Services.VerifyNoOtherCalls();
        Endpoints.VerifyNoOtherCalls();
    }

    public void Dispose() => App.Dispose();
}
