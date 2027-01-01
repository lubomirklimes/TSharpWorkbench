. (Join-Path $PSScriptRoot 'ci-common.ps1')
. (Join-Path $PSScriptRoot 'tvdemo-fixture.ps1')
$checks = 0
function Check-Throws([scriptblock]$Body) {
    $threw = $false
    try { & $Body } catch { $threw = $true }
    if (!$threw) { throw 'Expected fail-closed rejection did not occur.' }
    $script:checks++
}
foreach ($file in Get-ChildItem $PSScriptRoot -Filter '*.ps1') {
    $tokens = $null; $errors = $null
    [System.Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$errors) | Out-Null
    if ($errors.Count) { throw ($errors | Out-String) }
    $checks++
}
Assert-AppVersion '1.2.3' 'v1.2.3'; $checks++
Assert-AppVersion '1.2.3-rc.1' 'v1.2.3-rc.1'; $checks++
Check-Throws { Assert-AppVersion '01.2.3' }
Check-Throws { Assert-AppVersion '1.2.3-01' }
Check-Throws { Assert-AppVersion '1.2.3' 'v1.2.4' }
Assert-ReleasePolicy 'workflow_dispatch' 'refs/heads/main' 'abc' 'abc' $true; $checks++
Assert-ReleasePolicy 'push' 'refs/tags/v1.2.3' 'abc' 'abc' $true; $checks++
Check-Throws { Assert-ReleasePolicy 'workflow_dispatch' 'refs/heads/master' 'abc' 'abc' $true }
Check-Throws { Assert-ReleasePolicy 'workflow_dispatch' 'refs/tags/v1.2.3' 'abc' 'abc' $true }
Check-Throws { Assert-ReleasePolicy 'push' 'refs/tags/v1.2.3' 'abc' 'abc' $false }
Check-Throws { Assert-ReleasePolicy 'push' 'refs/tags/v1.2.3' 'abc' 'def' $true }
Check-Throws { Assert-ReleasePolicy 'push' 'refs/heads/main' 'abc' 'abc' $true }
$testRoot = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts/ci-review/script-tests'
New-Item -ItemType Directory -Force $testRoot | Out-Null
$trx = Join-Path $testRoot 'gate.trx'
'<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary><Counters total="2" executed="2" passed="2" /></ResultSummary></TestRun>' | Set-Content $trx
Assert-NoSkippedTests $trx 2 | Out-Null; $checks++
Check-Throws { Assert-NoSkippedTests $trx 3 }
'<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary><Counters total="2" executed="1" passed="1" /></ResultSummary></TestRun>' | Set-Content $trx
Check-Throws { Assert-NoSkippedTests $trx }
Check-Throws { Assert-PackageFiles $testRoot (Get-NativeRid) }
Assert-AppVersion '2.0.0-rc.1' 'v2.0.0-rc.1'; $checks++
if ((Get-PrereleaseFlag '2.0.0-rc.1') -cne 'true' -or (Get-PrereleaseFlag '2.0.0') -cne 'false') { throw 'Preview/stable release flag mismatch.' }; $checks++
$sha = 'a' * 40; $peeled = 'b' * 40
$tags = @("$sha`trefs/tags/v1.9.0", "$sha`trefs/tags/v1.10.0", "$peeled`trefs/tags/v1.10.0^{}",
    "$sha`trefs/tags/v1.11.0-preview.1", "$sha`trefs/tags/v2.0.0", "$sha`trefs/tags/v1.010.0")
$latest = Select-StableFrameworkTag $tags 1
if ($latest.tag -cne 'v1.10.0' -or $latest.commit -cne $peeled) { throw 'Numeric stable-tag/peeled-commit selection failed.' }; $checks++
Check-Throws { Select-StableFrameworkTag @("$sha`trefs/tags/v2.0.0", "$sha`trefs/tags/v1.2.0-rc.1") 1 }
$selection = [pscustomobject]@{ repository = 'https://github.com/lubomirklimes/TSharpVision.git'; tag = 'v1.2.0'; commit = $sha;
    discoveredUtc = '2026-01-01T00:00:00Z'; appVersion = '1.2.0-preview.1'; frameworkVersion = '1.5.0'; policy = 'latest-stable-matching-major' }
Assert-FixtureSelection $selection '1.2.0-preview.1' '1.5.0'; $checks++
Check-Throws { Assert-FixtureSelection $selection '2.0.0' '1.5.0' }
Check-Throws { Assert-FixtureSelection $selection '1.2.0-preview.1' '2.0.0' }
# Preview-aware fixture selection (pure; no network). Product and dependency versions are separate inputs.
$preview = 'c' * 40; $previewPeeled = 'd' * 40; $stable2 = 'e' * 40
$published = @("$sha`trefs/tags/v1.5.0", "$preview`trefs/tags/v2.0.0-preview.1", "$previewPeeled`trefs/tags/v2.0.0-preview.1^{}")
$pick = Select-FrameworkFixtureTag $published '2.0.0-preview.1' '2.0.0-preview.1'
if ($pick.tag -cne 'v2.0.0-preview.1' -or $pick.commit -cne $previewPeeled -or $pick.policy -cne 'exact-prerelease-dependency') { throw 'Exact annotated prerelease dependency tag was not selected.' }; $checks++
$pick = Select-FrameworkFixtureTag @("$preview`trefs/tags/v2.0.0-preview.1") '2.0.0-preview.2' '2.0.0-preview.1'
if ($pick.commit -cne $preview -or $pick.policy -cne 'exact-prerelease-dependency') { throw 'Lightweight prerelease tag was not selected.' }; $checks++
$pick = Select-FrameworkFixtureTag @($published + "$stable2`trefs/tags/v2.1.0") '2.0.0-preview.1' '2.0.0-preview.2'
if ($pick.tag -cne 'v2.1.0' -or $pick.policy -cne 'latest-stable-matching-major') { throw 'Missing prerelease tag did not fall back to the latest stable tag.' }; $checks++
Check-Throws { Select-FrameworkFixtureTag $published '2.0.0-preview.1' '2.0.0-preview.2' }
# A release candidate takes its own tag among the earlier previews of the same version, never another prerelease.
$candidates = @($published + "$sha`trefs/tags/v2.0.0-preview.2" + "$stable2`trefs/tags/v2.0.0-rc.1" + "$peeled`trefs/tags/v2.0.0-rc.1^{}" + "$sha`trefs/tags/v2.0.0-rc.10")
$pick = Select-FrameworkFixtureTag $candidates '2.0.0-rc.1' '2.0.0-rc.1'
if ($pick.tag -cne 'v2.0.0-rc.1' -or $pick.commit -cne $peeled -or $pick.policy -cne 'exact-prerelease-dependency') { throw 'The release candidate did not take its exact tag.' }; $checks++
Check-Throws { Select-FrameworkFixtureTag $published '2.0.0-rc.1' '2.0.0-rc.1' }
Check-Throws { Select-FrameworkFixtureTag $published '2.0.0' '2.0.0-preview.1' }
$pick = Select-FrameworkFixtureTag @($published + "$stable2`trefs/tags/v2.10.0" + "$sha`trefs/tags/v2.9.0" + "$sha`trefs/tags/v3.0.0") '2.0.0' '2.0.0'
if ($pick.tag -cne 'v2.10.0' -or $pick.commit -cne $stable2) { throw 'Stable candidate did not take the numerically latest stable tag of its major.' }; $checks++
$pick = Select-FrameworkFixtureTag @("$sha`trefs/tags/v2.0.0-preview.1", "$stable2`trefs/tags/v2.0.0") '2.0.0' '2.0.0-preview.1'
if ($pick.tag -cne 'v2.0.0') { throw 'A stable product must never take a prerelease fixture.' }; $checks++
Check-Throws { Select-FrameworkFixtureTag @("$sha`trefs/tags/v3.0.0", "$sha`trefs/tags/v1.5.0") '2.0.0' '2.0.0' }
# A prerelease product on a stable dependency takes the latest stable tag of the major, never a prerelease of that dependency.
$released = @($candidates + "$sha`trefs/tags/v2.0.0" + "$stable2`trefs/tags/v2.0.0^{}" + "$sha`trefs/tags/v2.1.0-rc.1" + "$sha`trefs/tags/v3.0.0")
$pick = Select-FrameworkFixtureTag $released '2.0.0-rc.1' '2.0.0'
if ($pick.tag -cne 'v2.0.0' -or $pick.commit -cne $stable2 -or $pick.policy -cne 'latest-stable-matching-major') { throw 'A prerelease product did not take the stable tag of its stable dependency.' }; $checks++
$pick = Select-FrameworkFixtureTag $released '2.0.0-rc.1' '2.0.0-rc.1'
if ($pick.tag -cne 'v2.0.0-rc.1' -or $pick.policy -cne 'exact-prerelease-dependency') { throw 'The stable release displaced the exact tag of a prerelease dependency.' }; $checks++
Check-Throws { Select-FrameworkFixtureTag $candidates '2.0.0-rc.1' '2.0.0' }
$exact = [pscustomobject]@{ repository = 'https://github.com/lubomirklimes/TSharpVision.git'; tag = 'v2.0.0-preview.1'; commit = $previewPeeled;
    discoveredUtc = '2026-12-29T00:00:00Z'; appVersion = '2.0.0-preview.1'; frameworkVersion = '2.0.0-preview.1'; policy = 'exact-prerelease-dependency' }
Assert-FixtureSelection $exact '2.0.0-preview.1' '2.0.0-preview.1'; $checks++
Check-Throws { Assert-FixtureSelection $exact '2.0.0' '2.0.0-preview.1' }
Check-Throws { Assert-FixtureSelection ([pscustomobject]@{ repository = $exact.repository; tag = 'v2.0.0-preview.9'; commit = $previewPeeled;
    discoveredUtc = $exact.discoveredUtc; appVersion = '2.0.0-preview.1'; frameworkVersion = '2.0.0-preview.1'; policy = 'exact-prerelease-dependency' }) '2.0.0-preview.1' '2.0.0-preview.1' }
Check-Throws { Assert-FixtureSelection ([pscustomobject]@{ repository = $exact.repository; tag = 'v2.0.0-preview.1'; commit = $previewPeeled;
    discoveredUtc = $exact.discoveredUtc; appVersion = '2.0.0-preview.1'; frameworkVersion = '2.0.0-preview.1'; policy = 'latest-stable-matching-major' }) '2.0.0-preview.1' '2.0.0-preview.1' }
Check-Throws { Assert-FixtureSelection ([pscustomobject]@{ repository = $exact.repository; tag = 'v2.0.0-preview.1'; commit = 'main';
    discoveredUtc = $exact.discoveredUtc; appVersion = '2.0.0-preview.1'; frameworkVersion = '2.0.0-preview.1'; policy = 'exact-prerelease-dependency' }) '2.0.0-preview.1' '2.0.0-preview.1' }
# A stable dependency qualifies the latest stable tag of its major, whatever the product version; the fixture then uses the packages of that tag.
$pick = Select-FrameworkFixtureTag @($released + "$sha`trefs/tags/v2.3.1" + "$sha`trefs/tags/v2.3.0") '2.0.0-rc.1' '2.0.0'
if ($pick.tag -cne 'v2.3.1' -or (Get-FixtureFrameworkVersion $pick) -cne '2.3.1' -or (Get-FixtureFrameworkVersion $exact) -cne '2.0.0-preview.1') { throw 'The fixture packages must have the version of the selected tag.' }; $checks++
function Check-Refused([scriptblock]$Body, [string]$Reason) {
    $message = ''
    try { & $Body | Out-Null } catch { $message = $_.Exception.Message }
    if ($message -notmatch $Reason) { throw "Expected a refusal matching '$Reason', got: '$message'" }
    $script:checks++
}
$fixtureRoot = Join-Path $testRoot 'tvdemo-packages'
if (Test-Path -LiteralPath $fixtureRoot) { Remove-Item -LiteralPath $fixtureRoot -Recurse -Force }
$sampleSource = Join-Path $fixtureRoot 'source/samples/TSharpVision.Samples.TVDemo'; New-Item -ItemType Directory -Force $sampleSource | Out-Null
$sampleProject = Join-Path $sampleSource 'TSharpVision.Samples.TVDemo.csproj'
$sampleText = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src\TSharpVision.Graphics\TSharpVision.Graphics.csproj" />
    <ProjectReference Include="../../extensions/TSharpVision.HexView/TSharpVision.HexView.csproj" />
  </ItemGroup>
  <ItemGroup><EmbeddedResource Include="Assets\TVDemo-*.png" LogicalName="%(Filename)%(Extension)" /></ItemGroup>
</Project>
'@
$sampleText | Set-Content $sampleProject
$packageProject = New-TvDemoPackageProject $sampleProject (Join-Path $fixtureRoot 'package') (Join-Path $fixtureRoot 'packages') '2.3.1'
[xml]$generated = Get-Content -LiteralPath $packageProject -Raw
$packageReferences = @($generated.SelectNodes('//PackageReference') | ForEach-Object { "$($_.Include) $($_.Version)" })
if ($generated.SelectNodes('//ProjectReference').Count -or ($packageReferences -join '; ') -cne 'TSharpVision.Graphics [2.3.1]; TSharpVision.HexView [2.3.1]' -or
    $generated.SelectNodes('//EmbeddedResource').Count -ne 1) { throw 'Framework project references must become exact packages, with the rest of the project kept.' }; $checks++
# Without the packages the fixture fails; the framework sources beside it are not a substitute.
$emptyFeed = Join-Path $fixtureRoot 'empty-feed'; New-Item -ItemType Directory $emptyFeed | Out-Null
$feedConfig = Join-Path $fixtureRoot 'empty.config'
"<configuration><packageSources><clear /><add key=`"empty`" value=`"$emptyFeed`" /></packageSources></configuration>" | Set-Content $feedConfig
Check-Refused { Restore-TvDemoPackages $packageProject (Join-Path $fixtureRoot 'build') '2.3.1' $feedConfig } 'published TSharpVision 2\.3\.1 packages of TVDemo cannot be restored'
$global:LASTEXITCODE = 0 # the refused restore was expected; a CI step ends with the exit code of its last program
$sampleText.Replace('TSharpVision.HexView', 'Other.Library') | Set-Content $sampleProject
Check-Refused { New-TvDemoPackageProject $sampleProject (Join-Path $fixtureRoot 'foreign') (Join-Path $fixtureRoot 'packages') '2.3.1' } 'not a published framework package: Other\.Library'
# The evidence of a restored and built fixture, and each way in which it can be wrong.
$evidenceRoot = Join-Path $fixtureRoot 'evidence'; $assetsFile = Join-Path $evidenceRoot 'project.assets.json'; $outputFolder = Join-Path $evidenceRoot 'output'
function Set-FixtureEvidence([hashtable]$Change = @{}) {
    if (Test-Path -LiteralPath $evidenceRoot) { Remove-Item -LiteralPath $evidenceRoot -Recurse -Force }
    New-Item -ItemType Directory -Force $outputFolder | Out-Null
    $libraries = @{}; $cache = Join-Path $evidenceRoot 'packages'
    foreach ($id in 'TSharpVision', 'TSharpVision.Graphics', 'TSharpVision.HexView') {
        if ($id -ceq $Change['missing']) { continue }
        $version = if ($id -ceq $Change['otherVersion']) { '2.0.0-rc.1' } else { '2.3.1' }
        $folder = Join-Path $cache "$($id.ToLowerInvariant())/$version"; New-Item -ItemType Directory -Force (Join-Path $folder 'lib/net10.0') | Out-Null
        "package $id" | Set-Content (Join-Path $folder "lib/net10.0/$id.dll")
        @{ source = $(if ($id -ceq $Change['otherSource']) { 'C:\local-feed' } else { 'https://api.nuget.org/v3/index.json' }) } | ConvertTo-Json | Set-Content (Join-Path $folder '.nupkg.metadata')
        $from = if ($id -ceq $Change['otherCommit']) { $peeled } else { $sha }
        "<package><metadata><repository type=`"git`" commit=`"$from`" /></metadata></package>" | Set-Content (Join-Path $folder "$($id.ToLowerInvariant()).nuspec")
        $libraries["$id/$version"] = @{ type = $(if ($id -ceq $Change['project']) { 'project' } else { 'package' }); path = "$($id.ToLowerInvariant())/$version"; sha512 = 'x'; files = @("lib/net10.0/$id.dll") }
        "$(if ($id -ceq $Change['sourceBuilt']) { 'built from source' } else { 'package' }) $id" | Set-Content (Join-Path $outputFolder "$id.dll")
    }
    if ($Change['extra']) { 'extra' | Set-Content (Join-Path $outputFolder $Change['extra']) }
    @{ packageFolders = @{ $cache = @{} }; libraries = $libraries; project = @{ frameworks = @{ 'net10.0' = @{ dependencies = @{ 'TSharpVision.Graphics' = @{}; 'TSharpVision.HexView' = @{} } } } } } |
        ConvertTo-Json -Depth 8 | Set-Content $assetsFile
}
Set-FixtureEvidence
'application' | Set-Content (Join-Path $outputFolder 'TSharpVision.Samples.TVDemo.dll')
$evidence = Get-TvDemoPackageEvidence $assetsFile $outputFolder '2.3.1' $sha
if (@($evidence).Count -ne 3 -or @($evidence | Where-Object { $_.version -cne '2.3.1' -or $_.commit -cne $sha }).Count) { throw 'Package evidence of a correct fixture was not accepted.' }; $checks++
'built from source' | Set-Content (Join-Path $outputFolder 'TSharpVision.dll')
Check-Refused { Assert-TvDemoFramework $outputFolder $evidence } 'TSharpVision\.dll of TVDemo is not the file of the published package'
Check-Refused { Assert-TvDemoFramework $outputFolder @() } 'No package evidence'
$runFile = Join-Path $evidenceRoot 'run.json'; $published = @(@{ id = 'TSharpVision'; productVersion = "2.3.1+$sha" })
@{ targetIdentity = @{ frameworkVersion = "2.3.1+$sha" } } | ConvertTo-Json | Set-Content $runFile
if ((Assert-TvDemoLoadedFramework $runFile $published) -cne "2.3.1+$sha") { throw 'The framework reported by the target was not accepted.' }; $checks++
@{ targetIdentity = @{ frameworkVersion = '2.0.0-rc.1' } } | ConvertTo-Json | Set-Content $runFile
Check-Refused { Assert-TvDemoLoadedFramework $runFile $published } "ran with TSharpVision '2\.0\.0-rc\.1'"
foreach ($case in @(@{ missing = 'TSharpVision.HexView' }, 'did not resolve TSharpVision\.HexView 2\.3\.1'), @(@{ missing = 'TSharpVision' }, 'did not resolve TSharpVision 2\.3\.1'),
    @(@{ otherVersion = 'TSharpVision.Graphics' }, 'did not resolve TSharpVision\.Graphics 2\.3\.1'), @(@{ project = 'TSharpVision' }, 'not built from packages only'),
    @(@{ otherSource = 'TSharpVision' }, 'does not come from https://api\.nuget\.org'), @(@{ otherCommit = 'TSharpVision' }, 'was published from commit'),
    @(@{ sourceBuilt = 'TSharpVision.Graphics' }, 'is not the file of the published package'), @(@{ extra = 'TSharpVision.TableView.dll' }, 'of no resolved package: TSharpVision\.TableView\.dll')) {
    Set-FixtureEvidence $case[0]
    Check-Refused { Get-TvDemoPackageEvidence $assetsFile $outputFolder '2.3.1' $sha } $case[1]
}
$batchFile = Join-Path $testRoot 'tvdemo-batch.json'
@{ results = @() } | ConvertTo-Json | Set-Content $batchFile
Check-Throws { Assert-TvDemoExecution $batchFile }
@{ results = @(@{ scenarioId = 'release/tvdemo-about'; outcome = 'Passed'; checkpoints = @() }) } |
    ConvertTo-Json -Depth 6 | Set-Content $batchFile
Check-Throws { Assert-TvDemoExecution $batchFile }
@{ runRoot = 'test'; results = @(@{ scenarioId = 'release/tvdemo-about'; outcome = 'Passed'; reason = 'executed';
    checkpoints = @(@{ assertions = @(@{ id = 'about-title'; kind = 'screen-contains'; outcome = 'PASS' },
        @{ id = 'about-content'; kind = 'screen-contains'; outcome = 'FAIL' }) }) }) } |
    ConvertTo-Json -Depth 8 | Set-Content $batchFile
Check-Throws { Assert-TvDemoExecution $batchFile }
$short = '/tmp/tsw-0123456789ab'
Assert-CiUnixTempDirectory $short; $checks++
$socketBytes = Get-DiagnosticSocketBytes $short
if ($socketBytes -ne 84 -or (Get-DiagnosticSocketBytes ('/private' + $short)) -gt 96) { throw 'Unexpected diagnostic endpoint budget.' }; $checks++
Assert-DiagnosticSocketBudget ('/' + ('x' * 32)); $checks++
Check-Throws { Assert-DiagnosticSocketBudget ('/' + ('x' * 33)) }
Check-Throws { Assert-DiagnosticSocketBudget ('/' + ('é' * 17)) }
Check-Throws { Assert-CiUnixTempDirectory '/tmp' }
Check-Throws { Assert-CiUnixTempDirectory '/tmp/tsw-../../outside' }
Check-Throws { Assert-CiUnixTempDirectory '/tmp/tsw-short' }
Check-Throws { Assert-DiagnosticSocketBudget '/var/folders/20/jp1_0n3n7kndh6rnbqb5344m0000gn/T' }
$unixEnvironment = Get-CiTempEnvironment $short $true
foreach ($key in @('TMPDIR','TMP','TEMP')) { if ($unixEnvironment[$key] -cne $short) { throw 'Unix temp environment mismatch.' }; $checks++ }
$windowsEnvironment = Get-CiTempEnvironment $testRoot $false
if ($windowsEnvironment.ContainsKey('TMPDIR') -or $windowsEnvironment.TEMP -cne $testRoot -or $windowsEnvironment.TMP -cne $testRoot) { throw 'Windows temp behavior changed.' }; $checks++
$originalEnvironment = @{}
foreach ($key in @('TMPDIR','TMP','TEMP')) { $originalEnvironment[$key] = [Environment]::GetEnvironmentVariable($key, 'Process') }
$scopePath = Join-Path $testRoot 'scope-temp'; New-Item -ItemType Directory -Force $scopePath | Out-Null
$scope = Enter-CiTempScope $scopePath
try {
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $start.UseShellExecute = $false; $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    foreach ($argument in @('-NoProfile','-NonInteractive','-Command', '[Console]::Out.Write((@{TMPDIR=$env:TMPDIR; TMP=$env:TMP; TEMP=$env:TEMP} | ConvertTo-Json -Compress))')) { $start.ArgumentList.Add($argument) }
    $child = [Diagnostics.Process]::Start($start)
    try {
        if (!$child.WaitForExit(15000)) { $child.Kill($true); throw 'Child temp inheritance probe timed out.' }
        $inherited = $child.StandardOutput.ReadToEnd() | ConvertFrom-Json
        if ($child.ExitCode -ne 0) { throw 'Child temp inheritance probe failed.' }
        foreach ($key in @('TMPDIR','TMP','TEMP')) {
            if ($inherited.$key -cne [Environment]::GetEnvironmentVariable($key, 'Process')) { throw "Child did not inherit $key" }
            $checks++
        }
    } finally { $child.Dispose() }
} finally { Exit-CiTempScope $scope }
foreach ($key in $originalEnvironment.Keys) {
    if ([Environment]::GetEnvironmentVariable($key, 'Process') -cne $originalEnvironment[$key]) { throw "Temp scope did not restore $key" }
    $checks++
}
if ($scope.CreatedUnixDirectory -and (Test-Path -LiteralPath $scope.Directory)) { throw 'Owned Unix temp root was not cleaned up.' }; $checks++
Check-Throws {
    $failedScope = Enter-CiTempScope $scopePath
    try { throw 'Simulated phase failure' } finally { Exit-CiTempScope $failedScope }
}
foreach ($key in $originalEnvironment.Keys) {
    if ([Environment]::GetEnvironmentVariable($key, 'Process') -cne $originalEnvironment[$key]) { throw "Failed phase did not restore $key" }
    $checks++
}
@{ results = @(@{ scenarioId = 'sample/dialog/basic'; outcome = 'Passed'; checkpoints = @() }) } |
    ConvertTo-Json -Depth 6 | Set-Content $batchFile
Check-Throws { Assert-SampleScenarioSmoke $batchFile }
@{ runRoot = 'test'; results = @(@{ scenarioId = 'sample/dialog/basic'; outcome = 'Passed'; checkpoints = @(@{ assertions = @(@{ outcome = 'PASS' }) }) }) } |
    ConvertTo-Json -Depth 8 | Set-Content $batchFile
$sampleEvidence = Assert-SampleScenarioSmoke $batchFile
if ($sampleEvidence.checkpoints -ne 1 -or $sampleEvidence.assertions -ne 1) { throw 'Scenario evidence counts were not checked.' }; $checks++
# Semantic scenario evidence is fail-closed: missing scenarios, a duplicate, an unpassed one and missing evidence are rejected.
$semanticRun = Join-Path $testRoot 'semantic-run'; New-Item -ItemType Directory -Force $semanticRun | Out-Null
$semanticResults = @(foreach ($id in 'semantic/workflow','semantic/nested-modal','semantic/outcomes','semantic/mixed-input','semantic/shared-provider') {
    @{ steps = @(@{ step = 1; result = @{ met = $true } }) } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $semanticRun "$($id.Replace('/','-'))--semantic--80x25.semantic.json")
    @{ scenarioId = $id; outcome = 'Passed'; reason = 'executed'; checkpoints = @(@{ assertions = @(@{ outcome = 'PASS' }) }) } })
@{ runRoot = $semanticRun; results = $semanticResults } | ConvertTo-Json -Depth 8 | Set-Content $batchFile
if (@((Assert-SemanticScenarios $batchFile).scenarios).Count -ne 5) { throw 'Semantic scenario evidence was not counted.' }; $checks++
@{ runRoot = $semanticRun; results = @($semanticResults | Select-Object -First 4) } | ConvertTo-Json -Depth 8 | Set-Content $batchFile
Check-Throws { Assert-SemanticScenarios $batchFile }
@{ runRoot = $semanticRun; results = @($semanticResults | Select-Object -First 4) + $semanticResults[0] } | ConvertTo-Json -Depth 8 | Set-Content $batchFile
Check-Throws { Assert-SemanticScenarios $batchFile }
$semanticResults[2].outcome = 'Failed'
@{ runRoot = $semanticRun; results = $semanticResults } | ConvertTo-Json -Depth 8 | Set-Content $batchFile
Check-Throws { Assert-SemanticScenarios $batchFile }
$semanticResults[2].outcome = 'Passed'; Remove-Item (Join-Path $semanticRun 'semantic-outcomes--semantic--80x25.semantic.json')
@{ runRoot = $semanticRun; results = $semanticResults } | ConvertTo-Json -Depth 8 | Set-Content $batchFile
Check-Throws { Assert-SemanticScenarios $batchFile }
# The tests that need a Linux pseudo-terminal run in the Linux job, all of them, and in no other.
$tokens = $null; $errors = $null
$ciScript = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'ci-workbench.ps1'), [ref]$tokens, [ref]$errors)
foreach ($class in 'OwnedTerminalProcessTests', 'TerminalRecorderTests') {
    $selections = @($ciScript.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Test-Selection' -and $n.Extent.Text -match "~$class'" }, $true))
    $condition = $selections | Select-Object -First 1; while ($condition -and $condition -isnot [System.Management.Automation.Language.IfStatementAst]) { $condition = $condition.Parent }
    $tests = [regex]::Matches((Get-Content (Join-Path $PSScriptRoot "../tests/TSharpWorkbench.Tests/Core/$class.cs") -Raw), '\[(PseudoTerminalFact|TerminalRecorderFact|Fact|InlineData\()').Count
    if ($selections.Count -ne 1 -or !$condition -or $condition.Clauses[0].Item1.Extent.Text -cne '$IsLinux' -or $selections[0].Extent.Text -notmatch " $tests$") { throw "The Linux job must require all $tests tests of $class." }; $checks++
}
Write-Output "$checks script checks passed."
