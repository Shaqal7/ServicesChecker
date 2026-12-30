using System.ServiceProcess;

namespace ServicesChecker.TestHelper;

/// <summary>
/// A Windows service whose process outlives it: after the service reported that it stopped, the process keeps its file
/// open for a while, as a real service does while it cleans up.
/// </summary>
internal static class TestServiceHost
{
    public static void Run(string heldFile, TimeSpan linger)
    {
        // The content is the process id, so a test can kill the process.
        File.WriteAllText(heldFile + ".pid", Environment.ProcessId.ToString());
        using var held = new FileStream(heldFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        // Returns when the service is stopped.
        ServiceBase.Run(new LingeringService());
        Thread.Sleep(linger);
    }

    private sealed class LingeringService : ServiceBase;
}
