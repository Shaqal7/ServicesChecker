# Turns the failed tests in the console output of `dotnet test` into workflow error annotations, which
# the run page shows without signing in (the log itself needs a GitHub account).
param([string]$LogPath = 'test-output.log')

function Format-Data([string]$text) {
    $text -replace '%', '%25' -replace "`r", '%0D' -replace "`n", '%0A'
}

function Format-Property([string]$text) {
    (Format-Data $text) -replace ':', '%3A' -replace ',', '%2C'
}

if (-not (Test-Path -LiteralPath $LogPath)) {
    Write-Output "::error title=Tests::No test output at $LogPath"
    exit 0
}

$lines = @(Get-Content -LiteralPath $LogPath)
$found = 0
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -notmatch '^\s+Failed (.+) \[[^\]]+\]\s*$') { continue }
    $name = $Matches[1]
    $detail = [System.Collections.Generic.List[string]]::new()
    for ($j = $i + 1; $j -lt $lines.Count -and $detail.Count -lt 40; $j++) {
        if ($lines[$j] -match '^\s+(Passed|Failed|Skipped) .+ \[[^\]]+\]\s*$') { break }
        $detail.Add($lines[$j].TrimEnd())
    }
    $found++
    Write-Output ("::error title={0}::{1}" -f (Format-Property $name), (Format-Data ($detail -join "`n")))
}

if ($found -eq 0) {
    # No failed test: the test host crashed or the run was aborted. Show the end of the output instead.
    $tail = $lines | Select-Object -Last 30
    Write-Output ("::error title=Test run failed without a failed test::{0}" -f (Format-Data ($tail -join "`n")))
}
