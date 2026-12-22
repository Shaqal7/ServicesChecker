using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Services;

/// <summary>Builds the <c>cmd</c> script that replaces the application files after the running process has exited.</summary>
public static class UpdateScriptBuilder
{
    /// <summary>Exit code of the process check that means "another process of this executable is running".</summary>
    private const int ProcessRunningExitCode = 1;

    /// <summary>Retries and wait (seconds) of <c>robocopy</c> for a locked file; short so that a locked file cannot stall the update.</summary>
    private const string RobocopyRetryOptions = "/R:2 /W:1";

    public static string Build(
        string appDir,
        string stagingPath,
        string stagingRoot,
        string logPath,
        string exePath,
        int currentPid)
    {
        var protectedFilesExclusion = string.Join(" ",
            ConfigurationFiles.ProtectedFileNames.Select(f => $"\"{f}\""));

        // The runtime directories belong to the installation: a release package that holds them must not reach the
        // user's files. robocopy matches /XD against the source tree, hence the paths in the staging folder.
        var excludedDirectories = string.Join(" ",
            new[] { ConfigurationFiles.LogsDirectoryName, ConfigurationFiles.LocksDirectoryName }
                .Select(d => $"\"{Path.Combine(stagingPath, d)}\""));

        var processName = Path.GetFileNameWithoutExtension(exePath);

        return $"""
            @echo off
            echo ===== ServicesChecker Update Script ===== > "{logPath}"
            echo Script started at %date% %time% >> "{logPath}"
            echo Staging path: {stagingPath} >> "{logPath}"
            echo App directory: {appDir} >> "{logPath}"
            echo Protected files: {protectedFilesExclusion} >> "{logPath}"
            echo Excluded directories: {excludedDirectories} >> "{logPath}"
            echo. >> "{logPath}"

            echo Waiting for application to close (PID: {currentPid})... >> "{logPath}"
            :wait
            tasklist /FI "PID eq {currentPid}" 2>NUL | find /I "{currentPid}" >NUL
            if %ERRORLEVEL%==0 (
                timeout /t 1 /nobreak >NUL
                goto wait
            )
            echo Application closed at %time%. >> "{logPath}"
            echo. >> "{logPath}"

            echo Checking for other running processes of {processName}... >> "{logPath}"
            {BuildProcessCheckCommand(processName, exePath)}
            if %ERRORLEVEL%==0 goto copy
            echo Another process of this executable is running or cannot be inspected. Update aborted, no files were copied. >> "{logPath}"
            goto finish

            :copy
            echo Listing files in staging directory: >> "{logPath}"
            dir "{stagingPath}" >> "{logPath}"
            echo. >> "{logPath}"

            echo Starting robocopy... >> "{logPath}"
            robocopy "{stagingPath}" "{appDir}" /E {RobocopyRetryOptions} /XF {protectedFilesExclusion} /XD {excludedDirectories} >> "{logPath}" 2>&1
            set ROBOCOPY_EXIT=%ERRORLEVEL%
            echo Robocopy exit code: %ROBOCOPY_EXIT% >> "{logPath}"
            echo Note: Exit codes 0-7 are success, 8+ indicate errors >> "{logPath}"
            echo. >> "{logPath}"

            echo Starting updated application... >> "{logPath}"
            start "" "{exePath}"
            echo Application started at %time%. >> "{logPath}"
            echo. >> "{logPath}"

            timeout /t 2 /nobreak >NUL

            echo Cleaning up staging directory... >> "{logPath}"
            rmdir /S /Q "{stagingRoot}" >> "{logPath}" 2>&1
            echo Cleanup complete. >> "{logPath}"
            echo. >> "{logPath}"

            :finish
            echo ===== Update script finished at %time% ===== >> "{logPath}"
            """;
    }

    /// <summary>
    /// PowerShell one-liner: exit code 1 when a process of the executable runs whose path equals <paramref name="exePath"/>
    /// or cannot be read; 0 otherwise.
    /// </summary>
    private static string BuildProcessCheckCommand(string processName, string exePath)
    {
        var escapedPath = exePath.Replace("'", "''");
        var escapedName = processName.Replace("'", "''");

        var command =
            $"$e='{escapedPath}'; " +
            $"$x=@(Get-Process -Name '{escapedName}' -ErrorAction SilentlyContinue | Where-Object {{ $p=$null; try {{ $p=$_.MainModule.FileName }} catch {{ }}; (-not $p) -or ($p -ieq $e) }}); " +
            $"if ($x.Count -gt 0) {{ exit {ProcessRunningExitCode} }} else {{ exit 0 }}";

        return $"powershell -NoProfile -NonInteractive -Command \"{command}\"";
    }
}
