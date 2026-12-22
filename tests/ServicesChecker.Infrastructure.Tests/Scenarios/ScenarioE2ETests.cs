using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.DependencyInjection;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Scenarios;

/// <summary>
/// Scenarios of the SC-1 plan on the application's own service registration: configuration files next to the
/// "executable" in a temporary directory, real ZIP archives, HTTP endpoints on localhost and the generated update
/// script. Only the Windows service manager is a test double.
/// </summary>
public class ScenarioE2ETests : IDisposable
{
    private readonly TempAppDirectory _app = new();
    private readonly FakeServiceManager _services = new();
    private readonly List<ServiceProvider> _providers = [];

    public void Dispose()
    {
        foreach (var provider in _providers)
            provider.Dispose();

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                _app.Dispose();
                return;
            }
            catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    [Fact]
    public async Task S14_Deploy_PackageFromZipWithARealEndpoint_EndsWithSuccessAfterTheEndpointAnswers()
    {
        using var endpoint = new LocalEndpoint();
        var (share, install) = Configure(endpoint.Url);
        Zip(Path.Combine(share, "AppB_1.0.zip"), 1, ("app.dll", "v1"), (@"bin\lib.dll", "lib"));
        File.WriteAllText(Path.Combine(install, "app.dll"), "v0");
        var (fetch, deployments) = Compose();

        (await fetch.FetchAsync("App B")).Report.Status.Should().Be(OperationStatus.Success);
        var report = await deployments.DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        File.ReadAllText(Path.Combine(install, "app.dll")).Should().Be("v1");
        File.ReadAllText(Path.Combine(install, "bin", "lib.dll")).Should().Be("lib");
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        endpoint.Requests.Should().BeGreaterThan(0, "the endpoint is checked over HTTP");
    }

    [Fact]
    public async Task S22_Deploy_EndpointAcceptsButNeverAnswers_EndsWithAWarningNamingTheAddress()
    {
        var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        try
        {
            var url = $"http://localhost:{((IPEndPoint)silent.LocalEndpoint).Port}/live";
            var (share, install) = Configure(url);
            Zip(Path.Combine(share, "AppB_1.0.zip"), 1, ("app.dll", "v1"));
            var (fetch, deployments) = Compose();
            await fetch.FetchAsync("App B");

            var report = await deployments.DeployAsync("App B").WaitAsync(TimeSpan.FromSeconds(60));

            report.Status.Should().Be(OperationStatus.Warning, Describe(report));
            report.Warnings.Should().Contain(w => w.Arguments.Contains(url));
            File.ReadAllText(Path.Combine(install, "app.dll")).Should().Be("v1", "there is no automatic rollback");
        }
        finally
        {
            silent.Stop();
        }
    }

    [Fact]
    public async Task S26_Update_NewZipOnTheShare_FetchesAndDeploys_ThenReportsNoChange()
    {
        using var endpoint = new LocalEndpoint();
        var (share, install) = Configure(endpoint.Url);
        Zip(Path.Combine(share, "AppB_1.0.zip"), 1, ("app.dll", "v1"));
        var (_, deployments) = Compose();

        var first = await deployments.UpdateAsync("App B");
        Zip(Path.Combine(share, "AppB_2.0.zip"), 2, ("app.dll", "v2"));
        var second = await deployments.UpdateAsync("App B");
        _services.ClearCalls();
        var third = await deployments.UpdateAsync("App B");

        first.Status.Should().Be(OperationStatus.Success, Describe(first));
        second.Status.Should().Be(OperationStatus.Success, Describe(second));
        File.ReadAllText(Path.Combine(install, "app.dll")).Should().Be("v2");
        third.Status.Should().Be(OperationStatus.NoChange, Describe(third));
        _services.Calls.Should().BeEmpty();
        (await deployments.GetInfoAsync("App B"))!.DeployedVersion.Should().Be("AppB_2.0");
    }

    [Fact]
    public async Task S32_UpdateScript_CopiesTheNewRelease_AndLeavesProtectedFilesLogsAndLocksUntouched()
    {
        // A harmless console program with a unique name stands in for the application the script starts again.
        var exePath = _app.File($"sc-upd-{Guid.NewGuid():N}.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), exePath);
        var stagingRoot = _app.File("_update_staging");
        var staging = Path.Combine(stagingRoot, "extracted");
        var log = Path.Combine(ConfigurationFiles.LogsDirectoryName, "operations-20260101.log");
        var held = Path.Combine(ConfigurationFiles.LocksDirectoryName, "deployment.lock");
        // _update.log is protected too, but the script itself writes it.
        var local = ConfigurationFiles.ProtectedFileNames.Where(name => name != ConfigurationFiles.UpdateLog).ToList();
        foreach (var name in local)
        {
            _app.Write(name, "local " + name);
            _app.Write(Path.Combine("_update_staging", "extracted", name), "release " + name);
        }

        // A release package should hold no logs or locks folder, but one that does must not reach the user's files.
        var onlyInPackage = Path.Combine(ConfigurationFiles.LogsDirectoryName, "from-the-package.log");
        _app.Write(log, "local " + log);
        _app.Write(held, "local " + held);
        foreach (var name in new[] { log, held, onlyInPackage })
            _app.Write(Path.Combine("_update_staging", "extracted", name), "release " + name);

        _app.Write("ServicesChecker.dll", "old");
        _app.Write(Path.Combine("_update_staging", "extracted", "ServicesChecker.dll"), "new release");
        var updateLog = _app.File(ConfigurationFiles.UpdateLog);
        var scriptPath = Path.Combine(stagingRoot, "_update.cmd");
        File.WriteAllText(scriptPath, UpdateScriptBuilder.Build(_app.Path, staging, stagingRoot, updateLog, exePath, ExitedProcessId()));

        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/C \"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _app.Path
        };
        // The script calls tasklist, find, timeout and powershell by name: take the ones of Windows.
        info.Environment["PATH"] = string.Join(';', Environment.SystemDirectory,
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0"));
        using var script = Process.Start(info)!;
        try
        {
            await script.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
        }
        finally
        {
            if (!script.HasExited)
                script.Kill(entireProcessTree: true);
        }

        var scriptLog = File.ReadAllText(updateLog);
        _app.Read("ServicesChecker.dll").Should().Be("new release", scriptLog);
        foreach (var name in local.Append(log).Append(held))
            _app.Read(name).Should().Be("local " + name, scriptLog);
        File.Exists(_app.File(onlyInPackage)).Should().BeFalse(scriptLog);
    }

    private static int ExitedProcessId()
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/C exit 0")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        process.WaitForExit();
        return process.Id;
    }

    private (string Share, string Install) Configure(string endpointUrl)
    {
        var share = Directory.CreateDirectory(_app.File(@"share\appB")).FullName;
        var install = Directory.CreateDirectory(_app.File(@"install\appB")).FullName;
        _services.Add("Svc A");
        _services.Add("Svc B");
        _app.Write("settings.json", JsonSerializer.Serialize(new { packagesRoot = _app.File("work") }));
        _app.Write("packages.json", JsonSerializer.Serialize(new
        {
            packageSources = new[] { new { name = "App B", source = share, pick = "newestFile", action = "extract", target = "AppB" } },
            deployments = new[]
            {
                new
                {
                    name = "App B",
                    from = "App B",
                    installDir = install,
                    stopServices = new[] { "Svc A", "Svc B" },
                    verifyEndpoints = new[] { endpointUrl },
                    verifyTimeoutSeconds = 3
                }
            }
        }));
        return (share, install);
    }

    private (IPackageFetchService Fetch, IDeploymentService Deployments) Compose()
    {
        var services = new ServiceCollection().AddInfrastructure();
        services.Replace(ServiceDescriptor.Singleton(_app.FileSystem));
        services.Replace(ServiceDescriptor.Singleton<IWindowsServiceManager>(_services));
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return (provider.GetRequiredService<IPackageFetchService>(), provider.GetRequiredService<IDeploymentService>());
    }

    private static void Zip(string path, int day, params (string Name, string Content)[] entries)
    {
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name.Replace('\\', '/')).Open());
                writer.Write(content);
            }
        }

        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, day, 8, 0, 0, DateTimeKind.Utc));
    }

    private static string Describe(OperationReport report) =>
        string.Join("; ", report.Errors.Concat(report.Warnings).Select(m => $"{m.Code}({string.Join(", ", m.Arguments)})"));

    /// <summary>An HTTP endpoint on localhost that answers 200 to every request.</summary>
    private sealed class LocalEndpoint : IDisposable
    {
        private readonly HttpListener _listener = new();
        private int _requests;

        public LocalEndpoint()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Url = $"http://localhost:{port}/live/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = ServeAsync();
        }

        public string Url { get; }

        public int Requests => Volatile.Read(ref _requests);

        public void Dispose() => _listener.Close();

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync();
                    Interlocked.Increment(ref _requests);
                    context.Response.StatusCode = 200;
                    context.Response.Close();
                }
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // the listener was closed
            }
        }
    }
}
