using System.Globalization;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.TestHelper;

// A second ServicesChecker process for cross-process tests. Every command works on the application
// directory given as the second argument and answers on standard output with one line per event.
//
//   lock <appDir> <source|deployment> <name>   take the lock, print ACQUIRED or BUSY <code>,
//                                              hold it until a line (or end of input) arrives on stdin
//   state-update <appDir> <prefix> <count>     print READY, wait for a line on stdin (so several helpers start
//                                              together), add sources <prefix>-0..count-1 one update at a time,
//                                              print DONE <failures>
//   state-read <appDir> <milliseconds>         print READY, read the state in a loop, print DONE <reads>
//   log-append <appDir> <prefix> <count> [<start>]
//                                              print READY, wait for a line on stdin, append reports with
//                                              targets <prefix>-0..count-1, print DONE; with <start> (a UTC
//                                              date and time) the log clock starts there and moves 1 s per reading
//   wait <appDir>                              print READY and sleep until killed (a process to kill by name)
//   window <appDir> <close|ignore|restart>     show a window outside the screen, print READY; on a request to close
//                                              print CLOSING and exit (restart: after starting "wait" of the same
//                                              executable), or print IGNORED and stay
//   memory <appDir> <megabytes>                fill that much memory, print READY and sleep until killed (a process that
//                                              takes a moment to end)
//   service <appDir> <file> <milliseconds>     run as a Windows service that keeps <file> open; the process ends that long
//                                              after the service stopped (its id is in <file>.pid)
//   exit <appDir> <code> [<line>...]           print every line, then exit with <code>
//   read-stdin <appDir>                        read standard input to its end, print READ <characters>, exit 0
//   sleep <appDir> <milliseconds> <marker>     create <marker>.started, sleep, create <marker>.done, print SLEPT,
//                                              exit 0 (a slow post-deploy command a test can wait for)
//   spawn-child <appDir>                       start "wait" of ServicesChecker.TestHelper.exe (the original, also
//                                              from a renamed copy) as a child process, print CHILD <pid>, sleep
//                                              until killed
//   deploy-freeze <appDir> <config.json> <deployment> <files>
//                                              deploy (force) with the configuration in <config.json>; after
//                                              <files> copied files print FROZEN and hang, so the test can kill
//                                              the process in the middle of the copy

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: <command> <appDir> [arguments]");
    return 2;
}

var fileSystem = new AppDirectoryFileSystem(args[1]);

switch (args[0])
{
    case "lock":
    {
        var kind = args[2] == "source" ? OperationScopeKind.Source : OperationScopeKind.Deployment;
        var result = new FileOperationLock(fileSystem).TryAcquire(new OperationScope(kind, args[3]));
        if (!result.Acquired)
        {
            Console.WriteLine($"BUSY {result.Error!.Code}");
            return 0;
        }

        Console.WriteLine("ACQUIRED");
        Console.In.ReadLine();
        result.Handle!.Dispose();
        Console.WriteLine("RELEASED");
        return 0;
    }

    case "state-update":
    {
        var store = new JsonDeployStateStore(fileSystem, new DeployStateStoreOptions { LockTimeout = TimeSpan.FromSeconds(30) });
        var prefix = args[2];
        var count = int.Parse(args[3]);
        var failures = 0;
        Console.WriteLine("READY");
        Console.In.ReadLine();
        for (var i = 0; i < count; i++)
        {
            var key = $"{prefix}-{i}";
            var result = await store.UpdateAsync(state =>
            {
                state.Sources[key] = new SourceState { Version = key };
                return state;
            });
            if (!result.Saved)
            {
                failures++;
                Console.Error.WriteLine($"not saved: {result.Error}");
            }
        }

        Console.WriteLine($"DONE {failures}");
        return 0;
    }

    case "state-read":
    {
        var store = new JsonDeployStateStore(fileSystem, new DeployStateStoreOptions { LockTimeout = TimeSpan.FromSeconds(30) });
        var until = DateTime.UtcNow.AddMilliseconds(int.Parse(args[2]));
        var reads = 0;
        Console.WriteLine("READY");
        while (DateTime.UtcNow < until)
        {
            await store.ReadAsync();
            reads++;
        }

        Console.WriteLine($"DONE {reads}");
        return 0;
    }

    case "log-append":
    {
        var clock = args.Length > 4
            ? new SteppingTimeProvider(DateTimeOffset.Parse(args[4], CultureInfo.InvariantCulture), TimeSpan.FromSeconds(1))
            : TimeProvider.System;
        var log = new FileOperationLog(fileSystem, clock);
        var prefix = args[2];
        var count = int.Parse(args[3]);
        Console.WriteLine("READY");
        Console.In.ReadLine();
        for (var i = 0; i < count; i++)
        {
            await log.AppendAsync(new OperationReport
            {
                Operation = "test",
                Target = $"{prefix}-{i}",
                StartedAt = DateTimeOffset.Now,
                FinishedAt = DateTimeOffset.Now
            });
        }

        Console.WriteLine("DONE");
        return 0;
    }

    case "wait":
        Console.WriteLine("READY");
        Thread.Sleep(Timeout.Infinite);
        return 0;

    case "window":
        TestWindow.Run(ignoreClose: args[2] == "ignore");
        if (args[2] == "restart")
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
            {
                ArgumentList = { "wait", args[1] },
                UseShellExecute = false,
                CreateNoWindow = true
            })!.Dispose();
        }

        return 0;

    case "memory":
    {
        var blocks = Enumerable.Range(0, int.Parse(args[2], CultureInfo.InvariantCulture)).Select(_ => new byte[1024 * 1024]).ToList();
        blocks.ForEach(b => Array.Fill(b, (byte)1));
        Console.WriteLine("READY");
        Thread.Sleep(Timeout.Infinite);
        GC.KeepAlive(blocks);
        return 0;
    }

    case "service":
        TestServiceHost.Run(args[2], TimeSpan.FromMilliseconds(int.Parse(args[3], CultureInfo.InvariantCulture)));
        return 0;

    case "exit":
        foreach (var line in args.Skip(3))
            Console.WriteLine(line);
        return int.Parse(args[2], CultureInfo.InvariantCulture);

    case "read-stdin":
    {
        var input = Console.In.ReadToEnd();
        Console.WriteLine($"READ {input.Length}");
        return 0;
    }

    case "sleep":
    {
        var marker = args[3];
        File.WriteAllText(marker + ".started", string.Empty);
        Thread.Sleep(int.Parse(args[2], CultureInfo.InvariantCulture));
        File.WriteAllText(marker + ".done", string.Empty);
        Console.WriteLine("SLEPT");
        return 0;
    }

    case "spawn-child":
    {
        var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "ServicesChecker.TestHelper.exe"))
        {
            ArgumentList = { "wait", args[1] },
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        Console.WriteLine($"CHILD {child.Id}");
        Console.Out.Flush();
        Thread.Sleep(Timeout.Infinite);
        return 0;
    }

    case "deploy-freeze":
        return await FrozenDeployment.RunAsync(fileSystem, args[2], args[3], int.Parse(args[4], CultureInfo.InvariantCulture));

    default:
        Console.Error.WriteLine($"unknown command: {args[0]}");
        return 2;
}
