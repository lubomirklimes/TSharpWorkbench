# Functions only: source selection/provisioning and execution evidence for one real TVDemo.
function Select-StableFrameworkTag([string[]]$Lines, [int]$Major) {
    $tags = @{}
    foreach ($line in $Lines) {
        if ($line -match '^([0-9a-f]{40})\s+refs/tags/(v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*))(\^\{\})?$') {
            $name = $Matches[2]; $numeric = [version]$name.Substring(1)
            if ($numeric.Major -ne $Major) { continue }
            if (!$tags.ContainsKey($name) -or $Matches[6]) {
                $tags[$name] = @{ tag = $name; commit = $Matches[1]; numeric = $numeric }
            }
        }
    }
    $latest = @($tags.Values | Sort-Object { $_.numeric } -Descending)
    if (!$latest.Count) { throw "No stable v$Major.x.y tag found at the authoritative repository." }
    return $latest[0]
}
# The exact tag v<FrameworkVersion> (any SemVer, including a prerelease); its peeled commit when annotated. $null when absent.
function Find-ExactFrameworkTag([string[]]$Lines, [string]$FrameworkVersion) {
    $name = "v$FrameworkVersion"; $found = $null
    foreach ($line in $Lines) {
        if ($line -cmatch '^([0-9a-f]{40})\s+refs/tags/(\S+?)(\^\{\})?$' -and $Matches[2] -ceq $name) {
            if (!$found -or $Matches[3]) { $found = @{ tag = $name; commit = $Matches[1]; annotated = [bool]$Matches[3] } }
            elseif (!$found.annotated) { throw "Tag $name is listed twice at the authoritative repository." }
        }
    }
    return $found
}
$script:FixturePolicies = @('latest-stable-matching-major', 'exact-prerelease-dependency')
# One immutable TSharpVision source for the TVDemo gate. The supported major is that of the framework dependency (the Proxy's
# framework), read separately from the product version. A prerelease product whose dependency is a prerelease first takes the
# exact public tag of that dependency, else the latest stable tag of the major; a stable product only ever takes a stable tag.
function Select-FrameworkFixtureTag([string[]]$Lines, [string]$AppVersion, [string]$FrameworkVersion) {
    Assert-AppVersion $AppVersion; Assert-AppVersion $FrameworkVersion
    $major = [int]$FrameworkVersion.Split('.')[0]
    if ($AppVersion.Contains('-') -and $FrameworkVersion.Contains('-')) {
        $exact = Find-ExactFrameworkTag $Lines $FrameworkVersion
        if ($exact) { return @{ tag = $exact.tag; commit = $exact.commit; policy = 'exact-prerelease-dependency' } }
    }
    try { $stable = Select-StableFrameworkTag $Lines $major }
    catch { throw "No TVDemo fixture source: neither tag v$FrameworkVersion (for prerelease products) nor a stable v$major.x.y tag exists at the authoritative repository." }
    return @{ tag = $stable.tag; commit = $stable.commit; policy = 'latest-stable-matching-major' }
}
function Assert-FixtureSelection($Selection, [string]$AppVersion, [string]$FrameworkVersion) {
    $stableTag = '^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$'
    $fields = @($Selection.PSObject.Properties.Name)
    foreach ($field in 'repository','tag','commit','discoveredUtc','appVersion','frameworkVersion','policy') {
        if ($fields -notcontains $field) { throw "Invalid pinned TVDemo selection: '$field' is missing." }
    }
    if ($Selection.repository -cne 'https://github.com/lubomirklimes/TSharpVision.git' -or
        $Selection.commit -cnotmatch '^[0-9a-f]{40}$' -or !$Selection.discoveredUtc -or
        $Selection.appVersion -cne $AppVersion -or $Selection.frameworkVersion -cne $FrameworkVersion -or
        $script:FixturePolicies -cnotcontains $Selection.policy) { throw 'Invalid or mismatched pinned TVDemo selection.' }
    $major = [int]$FrameworkVersion.Split('.')[0]
    if ($Selection.policy -ceq 'exact-prerelease-dependency') {
        if (!$AppVersion.Contains('-') -or !$FrameworkVersion.Contains('-') -or $Selection.tag -cne "v$FrameworkVersion") {
            throw 'An exact prerelease fixture is allowed only for a prerelease product and must be the tag of its prerelease dependency.'
        }
    } elseif ($Selection.tag -cnotmatch $stableTag -or ([version]$Selection.tag.Substring(1)).Major -ne $major) {
        throw "A stable fixture must be a stable v$major.x.y tag."
    }
}
function Resolve-TvDemoSelection([string]$AppVersion, [string]$FrameworkVersion, [string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        $selection = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
        Assert-FixtureSelection $selection $AppVersion $FrameworkVersion
        return $selection
    }
    $repository = 'https://github.com/lubomirklimes/TSharpVision.git'
    $lines = @(& git ls-remote --tags $repository)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot discover public TSharpVision tags; no substitute fixture is permitted.' }
    $chosen = Select-FrameworkFixtureTag $lines $AppVersion $FrameworkVersion
    $selection = [ordered]@{ repository = $repository; tag = $chosen.tag; commit = $chosen.commit;
        discoveredUtc = [DateTime]::UtcNow.ToString('o'); appVersion = $AppVersion; frameworkVersion = $FrameworkVersion; policy = $chosen.policy }
    Assert-FixtureSelection ([pscustomobject]$selection) $AppVersion $FrameworkVersion
    $selection | ConvertTo-Json | Set-Content -LiteralPath $Path
    return [pscustomobject]$selection
}
function Build-TvDemoFixture($Selection, [string]$Directory) {
    $source = Join-Path $Directory 'source'
    if (Test-Path -LiteralPath $source) { throw 'Fixture source already exists; choose a fresh candidate output root.' }
    New-Item -ItemType Directory -Force -Path $source | Out-Null
    $archive = Join-Path $Directory 'source.tar.gz'
    # codeload pins the resolved commit, never a mutable branch or a tag re-resolution.
    Invoke-WebRequest -Uri "https://codeload.github.com/lubomirklimes/TSharpVision/tar.gz/$($Selection.commit)" -OutFile $archive
    Invoke-Checked tar @('-xzf', $archive, '--strip-components=1', '-C', $source) | Out-Host
    $projects = @(Get-ChildItem -LiteralPath $source -Recurse -Filter 'TSharpVision.Samples.TVDemo.csproj' -File)
    if ($projects.Count -ne 1) { throw 'The pinned source must contain exactly one real TVDemo project.' }
    $fixtureBuild = Join-Path $Directory 'build'
    Invoke-Checked dotnet @('build', $projects[0].FullName, '-c', 'Release', '--artifacts-path', $fixtureBuild, '-m:1',
        '-p:NuGetAudit=false', "-p:SourceRevisionId=$($Selection.commit)", '-p:EnableSourceControlManagerQueries=false') | Out-Host
    $executable = Join-Path $fixtureBuild 'bin/TSharpVision.Samples.TVDemo/release/TSharpVision.Samples.TVDemo.exe'
    if (!(Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'Real TVDemo executable missing after build.' }
    return @{ target = $executable; project = [IO.Path]::GetRelativePath($source, $projects[0].FullName);
        sourceArchiveSha256 = (Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant() }
}
function Assert-TvDemoExecution([string]$ResultsPath) {
    $batch = Get-Content -LiteralPath $ResultsPath -Raw | ConvertFrom-Json
    $results = @($batch.results)
    if ($results.Count -ne 1 -or $results[0].scenarioId -cne 'release/tvdemo-about' -or $results[0].outcome -cne 'Passed') {
        throw 'Mandatory TVDemo scenario did not execute exactly once and PASS.'
    }
    $assertions = @($results[0].checkpoints | ForEach-Object { $_.assertions })
    if ($assertions.Count -lt 2 -or @($assertions | Where-Object { $_.outcome -cne 'PASS' }).Count -gt 0 -or
        @($assertions | Where-Object { $_.id -ceq 'about-title' -and $_.kind -ceq 'screen-contains' }).Count -ne 1 -or
        @($assertions | Where-Object { $_.id -ceq 'about-content' -and $_.kind -ceq 'screen-contains' }).Count -ne 1) {
        throw 'Mandatory TVDemo title/content assertions must actually execute and pass.'
    }
    return @{ outcome = 'Passed'; scenario = $results[0].scenarioId; checkpoints = @($results[0].checkpoints).Count;
        assertions = $assertions.Count; runRoot = $batch.runRoot; reason = $results[0].reason }
}
