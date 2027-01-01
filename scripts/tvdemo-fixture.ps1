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
# TVDemo is compiled against the packages published for its own tag, never against the framework sources beside it.
$script:TvDemoName = 'TSharpVision.Samples.TVDemo'
$script:PublishedSource = 'https://api.nuget.org/v3/index.json'
function Get-FixtureFrameworkVersion($Selection) { return "$($Selection.tag)".Substring(1) }
# The application of the pinned source in a folder of its own: its project file as it is, except that each framework project
# reference becomes the package of the same name in exactly this version (never a newer one that happens to exist).
function New-TvDemoPackageProject([string]$SourceProject, [string]$Directory, [string]$PackagesDirectory, [string]$FrameworkVersion) {
    Assert-AppVersion $FrameworkVersion
    Copy-Item -LiteralPath (Split-Path $SourceProject -Parent) -Destination $Directory -Recurse
    $path = Join-Path $Directory ([IO.Path]::GetFileName($SourceProject))
    $xml = [System.Xml.XmlDocument]::new(); $xml.PreserveWhitespace = $true; $xml.Load($path)
    $references = @($xml.SelectNodes('//ProjectReference'))
    if (!$references.Count) { throw 'The pinned TVDemo project has no framework references.' }
    foreach ($reference in $references) {
        $name = [IO.Path]::GetFileNameWithoutExtension($reference.GetAttribute('Include').Replace('\', '/'))
        if ($name -cnotmatch '^TSharpVision(\.[A-Za-z0-9]+)*$') { throw "TVDemo references a project that is not a published framework package: $name" }
        $package = $xml.CreateElement('PackageReference')
        $package.SetAttribute('Include', $name); $package.SetAttribute('Version', "[$FrameworkVersion]")
        [void]$reference.ParentNode.ReplaceChild($package, $reference)
    }
    $xml.Save($path)
    # The folder carries its own props, so neither this repository's nor the framework repository's apply.
    @"
<Project>
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework><LangVersion>latest</LangVersion>
    <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
    <RestorePackagesPath>$([Security.SecurityElement]::Escape($PackagesDirectory))</RestorePackagesPath>
  </PropertyGroup>
</Project>
"@ | Set-Content (Join-Path $Directory 'Directory.Build.props')
    foreach ($file in 'Directory.Build.targets', 'Directory.Packages.props') { '<Project />' | Set-Content (Join-Path $Directory $file) }
    return $path
}
# Only the given NuGet configuration counts, and the packages go to a folder of this fixture: no machine cache can stand in.
function Restore-TvDemoPackages([string]$Project, [string]$ArtifactsDirectory, [string]$FrameworkVersion, [string]$ConfigFile) {
    try { Invoke-Checked dotnet @('restore', $Project, '--configfile', $ConfigFile, '--artifacts-path', $ArtifactsDirectory, '-p:NuGetAudit=false') | Out-Host }
    catch { throw "The published TSharpVision $FrameworkVersion packages of TVDemo cannot be restored; framework assemblies built from source are never used instead. $($_.Exception.Message)" }
}
# The restored graph and the built output: every framework library is the published package of this version and commit, and every
# framework assembly of the application is the file of that package. Returns what Assert-TvDemoFramework compares later.
function Get-TvDemoPackageEvidence([string]$AssetsFile, [string]$OutputDirectory, [string]$FrameworkVersion, [string]$Commit) {
    $assets = Get-Content -LiteralPath $AssetsFile -Raw | ConvertFrom-Json -AsHashtable
    $folders = @($assets.packageFolders.Keys)
    if ($folders.Count -ne 1) { throw 'The TVDemo fixture must restore into exactly one package folder of its own.' }
    $projects = @($assets.libraries.Keys | Where-Object { $assets.libraries[$_].type -cne 'package' })
    if ($projects.Count) { throw "TVDemo is not built from packages only: $($projects -join ', ')" }
    $declared = @($assets.project.frameworks.Values | ForEach-Object { $_.dependencies.Keys })
    $names = @($assets.libraries.Keys | Where-Object { $_ -match '^TSharpVision[./]' })
    foreach ($needed in @('TSharpVision') + $declared) {
        if ($names -cnotcontains "$needed/$FrameworkVersion") { throw "TVDemo did not resolve $needed $FrameworkVersion. Resolved: $($names -join ', ')" }
    }
    $evidence = foreach ($name in $names | Sort-Object) {
        $id, $version = $name.Split('/')
        if ($version -cne $FrameworkVersion) { throw "TVDemo resolved $id $version instead of $FrameworkVersion." }
        $folder = Join-Path $folders[0] $assets.libraries[$name].path
        $source = (Get-Content -LiteralPath (Join-Path $folder '.nupkg.metadata') -Raw | ConvertFrom-Json).source
        if ($source -cne $script:PublishedSource) { throw "$id $version does not come from $($script:PublishedSource): $source" }
        $nuspec = [System.Xml.XmlDocument]::new(); $nuspec.Load((Join-Path $folder "$($id.ToLowerInvariant()).nuspec"))
        $repository = $nuspec.SelectSingleNode("//*[local-name()='repository']")
        $built = if ($repository) { $repository.GetAttribute('commit') } else { '' }
        if ($built -cne $Commit) { throw "$id $version was published from commit '$built', not from the selected tag's $Commit." }
        $library = @($assets.libraries[$name].files | Where-Object { $_ -cmatch "^lib/[^/]+/$([regex]::Escape($id))\.dll$" })
        if ($library.Count -ne 1) { throw "$id $version does not contain exactly one $id.dll." }
        @{ id = $id; version = $version; source = $source; commit = $built; contentHash = $assets.libraries[$name].sha512
            assembly = "$id.dll"; sha256 = (Get-FileHash -LiteralPath (Join-Path $folder $library[0])).Hash.ToLowerInvariant()
            productVersion = "$((Get-Item -LiteralPath (Join-Path $folder $library[0])).VersionInfo.ProductVersion)" }
    }
    Assert-TvDemoFramework $OutputDirectory @($evidence)
    return @($evidence)
}
# The framework assemblies beside a TVDemo executable, as built or as prepared: all of the packages, unchanged, and no other.
function Assert-TvDemoFramework([string]$Directory, $Packages) {
    if (!@($Packages).Count) { throw 'No package evidence for the framework of TVDemo.' }
    $found = @(Get-ChildItem -LiteralPath $Directory -Recurse -File -Filter 'TSharpVision*.dll' | Where-Object { $_.Name -cne "$($script:TvDemoName).dll" })
    foreach ($package in $Packages) {
        $files = @($found | Where-Object { $_.Name -ceq $package.assembly })
        if ($files.Count -ne 1 -or $files[0].DirectoryName -ne (Get-Item -LiteralPath $Directory).FullName) { throw "TVDemo must have exactly one $($package.assembly), beside its executable." }
        if ((Get-FileHash -LiteralPath $files[0].FullName).Hash.ToLowerInvariant() -cne $package.sha256) {
            throw "$($package.assembly) of TVDemo is not the file of the published package $($package.id) $($package.version)."
        }
    }
    $foreign = @($found | Where-Object { @($Packages | ForEach-Object { $_.assembly }) -cnotcontains $_.Name })
    if ($foreign.Count) { throw "TVDemo has framework assemblies of no resolved package: $(@($foreign | ForEach-Object { $_.Name }) -join ', ')" }
}
# The framework version that the running target itself reported must be that of the package.
function Assert-TvDemoLoadedFramework([string]$RunFile, $Packages) {
    $loaded = (Get-Content -LiteralPath $RunFile -Raw | ConvertFrom-Json).targetIdentity.frameworkVersion
    $expected = @($Packages | Where-Object { $_.id -ceq 'TSharpVision' })[0].productVersion
    if (!$loaded -or $loaded -cne $expected) { throw "TVDemo ran with TSharpVision '$loaded' instead of the published '$expected'." }
    return $loaded
}
function Get-TvDemoSourceProject([string]$Source) {
    $projects = @(Get-ChildItem -LiteralPath $Source -Recurse -Filter "$($script:TvDemoName).csproj" -File)
    if ($projects.Count -ne 1) { throw 'The pinned source must contain exactly one real TVDemo project.' }
    return $projects[0].FullName
}
function Build-TvDemo([string]$Project, [string]$ArtifactsDirectory, [string]$Commit, [string[]]$Arguments = @()) {
    Invoke-Checked dotnet (@('build', $Project, '-c', 'Release', '--artifacts-path', $ArtifactsDirectory, '-m:1',
        '-p:NuGetAudit=false', "-p:SourceRevisionId=$Commit", '-p:EnableSourceControlManagerQueries=false') + $Arguments) | Out-Host
    $executable = Join-Path $ArtifactsDirectory "bin/$($script:TvDemoName)/release/$($script:TvDemoName)$(if ($IsWindows) { '.exe' } else { '' })"
    if (!(Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'Real TVDemo executable missing after build.' }
    return $executable
}
function Build-TvDemoFixture($Selection, [string]$Directory) {
    if (Test-Path -LiteralPath $Directory) { throw 'The TVDemo fixture already exists; choose a fresh candidate output root.' }
    $version = Get-FixtureFrameworkVersion $Selection
    $source = Join-Path $Directory 'source'
    New-Item -ItemType Directory -Force -Path $source | Out-Null
    $Selection | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Directory 'selection.json')
    $archive = Join-Path $Directory 'source.tar.gz'
    # codeload pins the resolved commit, never a mutable branch or a tag re-resolution.
    Invoke-WebRequest -Uri "https://codeload.github.com/lubomirklimes/TSharpVision/tar.gz/$($Selection.commit)" -OutFile $archive
    Invoke-Checked tar @('-xzf', $archive, '--strip-components=1', '-C', $source) | Out-Host
    $sourceProject = Get-TvDemoSourceProject $source
    $project = New-TvDemoPackageProject $sourceProject (Join-Path $Directory 'package') (Join-Path $Directory 'packages') $version
    $fixtureBuild = Join-Path $Directory 'build'
    Restore-TvDemoPackages $project $fixtureBuild $version (Join-Path $PSScriptRoot '../NuGet.Config')
    $executable = Build-TvDemo $project $fixtureBuild $Selection.commit @('--no-restore')
    $packages = Get-TvDemoPackageEvidence (Join-Path $fixtureBuild "obj/$($script:TvDemoName)/project.assets.json") (Split-Path $executable -Parent) $version $Selection.commit
    return @{ target = $executable; project = [IO.Path]::GetRelativePath($source, $sourceProject); packages = $packages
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
