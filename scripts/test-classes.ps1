<#
.SYNOPSIS
Runs built test assemblies one class per test host, with bounded time, and writes a per-class ledger.
.DESCRIPTION
A hanging class cannot hide the others: every class has its own process, temporary directory, result directory and TRX file, and
the blame collector names the test that was running when the inactivity limit ended the host. Classes that drive a physical console
or SDL window, or that look at the processes of the whole machine, run alone after all others.
Logs and results go below -Output, which can be as deep as you like. The temporary directories of the classes are elsewhere, in a
short directory of this run in the system's temporary folder: SQLite opens no database whose path has 260 characters or more on
Windows, and socket paths are shorter still on Unix. The directory of a class is deleted when all of it passed, and otherwise kept
and named (scratch.txt beside the results of the class).
Nothing is built or prepared here. Inputs of the tests (docs/build.md, "Targeted test inputs") are passed on from the environment.
Exit code 0 only when every discovered case ran to a result and none failed or hung; skipped cases are listed with their reasons.
With -RequireFixtures a skip for a missing fixture also fails the run (scripts/test-fixtures.ps1 provides them); what remains
skippable is another operating system, evidence and captures on request, and the external TSharpCommander.
.EXAMPLE
./scripts/test-classes.ps1 -Assembly <bin>/TSharpWorkbench.Tests/release/TSharpWorkbench.Tests.dll -Output artifacts/suite-1
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string[]]$Assembly,
    [Parameter(Mandatory)][string]$Output,
    [string[]]$Class = @(),
    [string]$Exclude = '',
    [int]$Parallel = 4,
    # Inactivity limit; the longest single test (catalog capacity: about 380 owned processes) needs about 130 seconds.
    [int]$HangSeconds = 300,
    [int]$ClassSeconds = 900,
    [switch]$RequireFixtures
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$root = [IO.Path]::GetFullPath((Join-Path $repo $Output))
if (!$root.StartsWith((Join-Path $repo 'artifacts') + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Output must be below artifacts/.' }
if (Test-Path -LiteralPath $root) { throw "Output already exists: $Output. Use a fresh directory." }
# The longest path that the tests build below their temporary directory needs about 175 characters.
$scratchLimit = 80
$scratch = Join-Path $(if ($IsWindows) { [IO.Path]::GetTempPath() } else { '/tmp' }) "tsw-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
if ($IsWindows -and "$scratch\000".Length -gt $scratchLimit) {
    throw "The temporary folder is too deep for the tests: $scratch\000 has $("$scratch\000".Length) characters, and at most $scratchLimit leave room for their databases (259 characters on Windows). Set TEMP and TMP to a shorter folder for this run."
}
New-Item -ItemType Directory -Force -Path $root | Out-Null
# Without -Force: a directory that is there already is not ours.
New-Item -ItemType Directory -Path $scratch | Out-Null
if (!$IsWindows) { [IO.File]::SetUnixFileMode($scratch, [IO.UnixFileMode]'UserRead, UserWrite, UserExecute') }
$started = 0

# These drive real console or SDL windows (focus, physical input), or inspect or stop processes by name across the machine.
$exclusive = 'NativeProxyCaptureTests|ProxyDriverTests|ProxySessionTests|WindowsBackendTests|ConsoleHostTests|SemanticSessionTests|SemanticEditorRunTests|SemanticInspectorRunTests|RealHostTests|RealRendererTests|SdlShutdownTests|CaptureWaitTests|DriverOutputTests|' +
    'TestWorkbenchHostTests|TestWorkbenchTuiTests|TestWorkbenchConsoleTests|TestWorkbenchNativeTests|TestWorkbenchGpuTests|ExternalScenarioTests|ExternalDocumentFreshnessTests|FixtureOnlyRegistrationTests|' +
    'LayoutSuggestionTests|RecorderTests|RecorderIntegrationTests|SmartRecordingTests|ProductQualificationTests|TargetExitRaceTests|FixIssuesTests|CompatibilityTests|TargetDiagnosticsUxTests|TvDemoDeploymentUxTests|ProxyProjectTests'

$work = foreach ($item in $Assembly) {
    $dll = (Resolve-Path -LiteralPath $item).Path
    $list = Join-Path $root ([IO.Path]::GetFileNameWithoutExtension($dll) + '.discovered.txt')
    & dotnet vstest $dll --ListFullyQualifiedTests "--ListTestsTargetPath:$list" | Out-Null
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $list)) { throw "Discovery failed: $item" }
    # Theory rows repeat the method name; a class is everything before the last dot of it.
    Get-Content -LiteralPath $list | ForEach-Object { ($_ -replace '\(.*$', '') -replace '\.[^.]+$', '' } | Group-Object |
        ForEach-Object { [pscustomobject]@{ Dll = $dll; Class = $_.Name; Short = $_.Name -replace '^.*\.', ''; Discovered = $_.Count; Exclusive = ($_.Name -replace '^.*\.', '') -match "^($exclusive)$" } }
}
if ($Class.Count) { $work = @($work | Where-Object { $Class -contains $_.Short }) }
if ($Exclude) { $work = @($work | Where-Object { $_.Class -notmatch $Exclude }) }
if (!$work) { throw 'No class selected.' }

function Start-Class($Item) {
    $name = "$([IO.Path]::GetFileNameWithoutExtension($Item.Dll) -replace '^TSharpWorkbench\.', '').$($Item.Short)"
    $dir = Join-Path $root $name; $temp = Join-Path $scratch "$((++$script:started))"
    New-Item -ItemType Directory -Force -Path $dir, $temp | Out-Null
    $info = [Diagnostics.ProcessStartInfo]::new('dotnet')
    foreach ($a in 'vstest', $Item.Dll, "--TestCaseFilter:FullyQualifiedName~$($Item.Class).", "--ResultsDirectory:$dir", '--logger:trx;LogFileName=result.trx',
        '--logger:console;verbosity=normal', "--Blame:CollectHangDump;TestTimeout=$($HangSeconds)s;DumpType=none") { $info.ArgumentList.Add($a) }
    $info.WorkingDirectory = $repo; $info.UseShellExecute = $false; $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true
    foreach ($v in 'TEMP', 'TMP', 'TMPDIR') { $info.Environment[$v] = $temp }
    # A result directory given by the caller is split per class, so that no two hosts write to the same place.
    foreach ($v in 'TSWB_PROXY_RESULTS', 'TSWB_EXTERNAL_RESULTS', 'TSWB_FIXTURE_RESULTS') {
        $sub = Join-Path $dir ($v -replace '^TSWB_|_RESULTS$', '').ToLowerInvariant(); New-Item -ItemType Directory -Force -Path $sub | Out-Null
        $info.Environment[$v] = $sub
    }
    $p = [Diagnostics.Process]::Start($info)
    [pscustomobject]@{ Item = $Item; Name = $name; Dir = $dir; Temp = $temp; Process = $p; Clock = [Diagnostics.Stopwatch]::StartNew(); Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync() }
}
function Complete-Class($Run) {
    $late = !$Run.Process.HasExited
    if ($late) { $Run.Process.Kill($true); $Run.Process.WaitForExit() }
    # A leftover child that inherited the pipes must not block the ledger.
    [void][Threading.Tasks.Task]::WaitAll(@($Run.Out, $Run.Err), 5000)
    $text = if ($Run.Out.IsCompletedSuccessfully) { $Run.Out.Result } else { '(output pipe held open by a leftover process)' }
    if ($Run.Err.IsCompletedSuccessfully) { $text += $Run.Err.Result }
    Set-Content -LiteralPath (Join-Path $Run.Dir 'console.log') -Value $text
    $cases = @(); $trx = Join-Path $Run.Dir 'result.trx'
    if (Test-Path -LiteralPath $trx) { $cases = @(([xml](Get-Content -LiteralPath $trx -Raw)).TestRun.Results.UnitTestResult | Where-Object { $_ }) }
    $by = @{}; foreach ($c in $cases) { $by[$c.outcome] = 1 + $by[$c.outcome] }
    $hang = $late -or $text -match 'Test host process crashed|Test Run Aborted|The active test run was aborted'
    $hung = ''
    $sequence = Get-ChildItem -LiteralPath $Run.Dir -Recurse -Filter 'Sequence_*.xml' | Select-Object -Last 1
    if ($hang -and $sequence) { $hung = @(([xml](Get-Content -LiteralPath $sequence.FullName -Raw)).TestSequence.Test | Where-Object { $_.Completed -ne 'True' } | ForEach-Object { $_.DisplayName }) -join '; ' }
    $problems = foreach ($c in $cases | Where-Object { $_.outcome -ne 'Passed' }) {
        $message = "$($c.Output.ErrorInfo.Message)$($c.Output.StdOut)"
        [pscustomobject]@{ class = $Run.Name; test = $c.testName; outcome = $c.outcome; duration = $c.duration; message = $message }
    }
    $row = [pscustomobject]@{ class = $Run.Name; discovered = $Run.Item.Discovered; executed = $cases.Count; passed = [int]$by['Passed']; failed = [int]$by['Failed']; skipped = [int]$by['NotExecuted'];
        hang = [bool]$hang; hungTest = $hung; seconds = [Math]::Round($Run.Clock.Elapsed.TotalSeconds, 1); exclusive = $Run.Item.Exclusive; exit = $Run.Process.ExitCode }
    Write-Host ('{0,-58} pass {1,3} fail {2,3} skip {3,3} {4} {5}s' -f $row.class, $row.passed, $row.failed, $row.skipped, $(if ($hang) { "HANG/ABORT $hung" } else { '' }), $row.seconds)
    if ($hang -or $row.failed -or $row.executed -lt $row.discovered) {
        Set-Content -LiteralPath (Join-Path $Run.Dir 'scratch.txt') -Value $Run.Temp; Write-Host "  temporary files kept: $($Run.Temp)"
    }
    else { try { Remove-Item -LiteralPath $Run.Temp -Recurse -Force -ErrorAction Stop } catch { Write-Host "  temporary files not deleted: $($Run.Temp): $($_.Exception.Message)" } }
    $script:rows.Add($row); foreach ($x in $problems) { $script:cases.Add($x) }
    $script:rows | ConvertTo-Json -AsArray | Set-Content (Join-Path $root 'ledger.json')
    $script:cases | ConvertTo-Json -AsArray | Set-Content (Join-Path $root 'not-passed.json')
}
$rows = [Collections.Generic.List[object]]::new(); $cases = [Collections.Generic.List[object]]::new()
foreach ($phase in @(@{ Items = @($work | Where-Object { !$_.Exclusive }); Width = $Parallel }, @{ Items = @($work | Where-Object Exclusive); Width = 1 })) {
    $queue = [Collections.Generic.Queue[object]]::new(); foreach ($i in $phase.Items) { $queue.Enqueue($i) }
    $running = [Collections.Generic.List[object]]::new()
    try {
        while ($queue.Count -or $running.Count) {
            while ($queue.Count -and $running.Count -lt $phase.Width) { $running.Add((Start-Class $queue.Dequeue())) }
            Start-Sleep -Milliseconds 200
            foreach ($r in @($running)) { if ($r.Process.HasExited -or $r.Clock.Elapsed.TotalSeconds -gt $ClassSeconds) { Complete-Class $r; [void]$running.Remove($r) } }
        }
    } finally { foreach ($r in $running) { if (!$r.Process.HasExited) { $r.Process.Kill($true) } } }
}
if (!(Get-ChildItem -LiteralPath $scratch -Force)) { Remove-Item -LiteralPath $scratch }
$sum = { param($n) [int]($rows | Measure-Object -Property $n -Sum).Sum }
$bad = @($rows | Where-Object { $_.hang -or $_.failed -or $_.executed -lt $_.discovered })
"TOTAL classes $($rows.Count) discovered $(& $sum discovered) executed $(& $sum executed) passed $(& $sum passed) failed $(& $sum failed) skipped $(& $sum skipped) hung $(@($rows | Where-Object hang).Count)" | Tee-Object -FilePath (Join-Path $root 'total.txt')
$missing = @($cases | Where-Object { $_.outcome -eq 'NotExecuted' -and $_.message -match 'test-fixtures\.ps1|TSW_PROXY_SDL_TEST|TSWB_(PRODUCT|SEMANTIC)_TARGET' })
foreach ($m in $missing) { Write-Host "$(if ($RequireFixtures) { 'REQUIRED' } else { 'fixture' }): $($m.test): $($m.message)" }
exit $(if ($bad.Count -or ($RequireFixtures -and $missing.Count)) { 1 } else { 0 })
