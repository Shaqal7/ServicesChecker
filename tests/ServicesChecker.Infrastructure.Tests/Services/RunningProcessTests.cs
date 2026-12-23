using System.ComponentModel;
using System.Diagnostics;
using FluentAssertions;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Infrastructure.Tests.Services;

public class RunningProcessTests
{
    [Fact]
    public void FindByName_ProcessOfAnotherAccount_IsListedInsteadOfFailingOrBeingSkipped()
    {
        // services.exe always runs as a protected SYSTEM process: a test process can neither read its module
        // nor reliably query whether it has exited, which is the case of a copy of the app run by another account.
        var find = () => RunningProcess.FindByName("services");

        find.Should().NotThrow();
        find().Should().NotBeEmpty().And.OnlyContain(p => p.Id > 0);
    }

    [Fact]
    public void FindByName_OwnProcess_IsListedWithItsPath()
    {
        using var own = Process.GetCurrentProcess();

        var found = RunningProcess.FindByName(own.ProcessName);

        found.Should().Contain(p => p.Id == own.Id && p.ExecutablePath != null);
    }

    [Fact]
    public void Inspect_UnreadableProcessStillRunning_IsListedWithoutAPath()
    {
        var process = RunningProcess.Inspect(42, "ServicesChecker", () => throw new Win32Exception(5), _ => true);

        process.Should().Be(new RunningProcess(42, "ServicesChecker", null));
    }

    [Fact]
    public void Inspect_UnreadableProcessThatIsGone_IsSkipped()
    {
        var process = RunningProcess.Inspect(42, "ServicesChecker", () => throw new InvalidOperationException(), _ => false);

        process.Should().BeNull();
    }

    [Fact]
    public void Inspect_ReadableProcess_IsListedWithItsPath()
    {
        var process = RunningProcess.Inspect(42, "ServicesChecker", () => @"D:\Apps\AppA\ServicesChecker.exe", _ => false);

        process.Should().Be(new RunningProcess(42, "ServicesChecker", @"D:\Apps\AppA\ServicesChecker.exe"));
    }
}
