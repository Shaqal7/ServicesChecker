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

    default:
        Console.Error.WriteLine($"unknown command: {args[0]}");
        return 2;
}
