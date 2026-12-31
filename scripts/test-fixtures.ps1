<#
.SYNOPSIS
Provisions the external inputs of the full test suite and writes environment.ps1 with their TSWB_* variables.
.DESCRIPTION
Needs a finished Release build of TSharpWorkbench.slnx in -Build. Everything is written below -Output, a fresh folder
under artifacts/. The original application folders stay unprepared; each prepared target is a separate copy made by the
Workbench itself. TVDemo comes from the public TSharpVision source at the exact commit scripts/tvdemo-fixture.ps1 selects,
built twice: with its own project references (another build of the framework version) and against the published packages.
Commander is not provisioned: its tests stay skipped unless their variables are set.
.EXAMPLE
./scripts/test-fixtures.ps1 -Build artifacts/full -Output artifacts/full-fixtures
. ./artifacts/full-fixtures/environment.ps1
./scripts/test-classes.ps1 -Assembly artifacts/full/bin/TSharpWorkbench.Tests/release/TSharpWorkbench.Tests.dll -Output artifacts/full-results
#>
param(
    [Parameter(Mandatory)][string]$Build,
    [Parameter(Mandatory)][string]$Output,
    # A folder made earlier by the Fixture phase of ci-workbench.ps1 (source/ and build/), used instead of a new download.
    [string]$TvDemo,
    [switch]$SkipTvDemo
)
. (Join-Path $PSScriptRoot 'ci-common.ps1')
. (Join-Path $PSScriptRoot 'tvdemo-fixture.ps1')
$repo = Split-Path $PSScriptRoot -Parent
$bin = Join-Path ([IO.Path]::GetFullPath($Build, (Get-Location).Path)) 'bin'
$out = [IO.Path]::GetFullPath($Output, (Get-Location).Path)
if (!$out.StartsWith((Join-Path $repo 'artifacts') + [IO.Path]::DirectorySeparatorChar)) { throw '-Output must be a folder below artifacts/.' }
if (Test-Path -LiteralPath $out) { throw "Output already exists: $out" }
$suffix = if ($IsWindows) { '.exe' } else { '' }
$cli = Join-Path $bin "TSharpWorkbench/release/TSharpWorkbench$suffix"
$ordinary = Join-Path $bin "ProxyOrdinary/release/ProxyOrdinary$suffix"
$semantic = Join-Path $bin "SemanticTarget/release/SemanticTarget$suffix"
foreach ($required in $cli, $ordinary, $semantic) { if (!(Test-Path -LiteralPath $required -PathType Leaf)) { throw "$required is missing. Build the solution and diagnostics/SemanticTarget into -Build first." } }
New-Item -ItemType Directory -Path $out | Out-Null
function New-PreparedTarget([string]$Target) {
    $lines = @(& $cli prepare $Target --root (Join-Path $out 'prepared') --execute 2>&1)
    if ($LASTEXITCODE -ne 0) { throw "Preparation of $Target failed:`n$($lines -join "`n")" }
    $prepared = @($lines | Where-Object { "$_" -match '^Prepared executable: ' })
    if ($prepared.Count -ne 1) { throw "Preparation of $Target did not report one executable." }
    return "$($prepared[0])".Substring('Prepared executable: '.Length)
}
$preparedOrdinary = New-PreparedTarget $ordinary
$variables = [ordered]@{
    TSWB_PROXY_PAYLOAD     = Join-Path $bin 'TSharpWorkbench/release/proxy-payload'
    TSWB_ORDINARY_TARGET   = $ordinary
    TSWB_PRODUCT_TARGET    = $preparedOrdinary
    TSWB_PROXY_TARGET      = $preparedOrdinary
    TSWB_PROXY_SCENARIO    = Join-Path $repo 'diagnostics/ProxyOrdinary/counter.scenario.json'
    TSWB_PROXY_CONTROLLER  = Join-Path $bin "ConsoleController/release/ConsoleController$suffix"
    TSWB_SEMANTIC_TARGET   = New-PreparedTarget $semantic
}
if (!$SkipTvDemo -and $IsWindows) {
    [xml]$props = Get-Content (Join-Path $repo 'Directory.Build.props')
    $appVersion = "$(@($props.Project.PropertyGroup | ForEach-Object { $_['Version'] } | Where-Object { $_ })[0].InnerText)"
    $framework = "$(@($props.Project.PropertyGroup | ForEach-Object { $_['TSharpVisionVersion'] } | Where-Object { $_ })[0].InnerText)"
    if ($TvDemo) { $fixture = [IO.Path]::GetFullPath($TvDemo, (Get-Location).Path) }
    else {
        $fixture = Join-Path $out 'tvdemo'
        $null = Build-TvDemoFixture (Resolve-TvDemoSelection $appVersion $framework (Join-Path $out 'fixture-selection.json')) $fixture
    }
    $local = Join-Path $fixture 'build/bin/TSharpVision.Samples.TVDemo/release/TSharpVision.Samples.TVDemo.exe'
    $sample = Join-Path $fixture 'source/samples/TSharpVision.Samples.TVDemo'
    foreach ($required in $local, $sample) { if (!(Test-Path -LiteralPath $required)) { throw "TVDemo fixture is incomplete: $required" } }
    # The same sources against the published packages. The folder carries its own props, so the repository's do not apply.
    $package = Join-Path $out 'tvdemo-package'
    Copy-Item -LiteralPath $sample -Destination $package -Recurse
    Remove-Item -LiteralPath (Join-Path $package 'TSharpVision.Samples.TVDemo.csproj')
    $references = foreach ($name in 'TSharpVision', 'TSharpVision.Graphics', 'TSharpVision.Drivers.SDL', 'TSharpVision.Drivers.Console',
        'TSharpVision.Drivers.Terminal', 'TSharpVision.CodeEditor', 'TSharpVision.HexView', 'TSharpVision.TableView', 'TSharpVision.Terminal') {
        "    <PackageReference Include=`"$name`" Version=`"$framework`" />"
    }
    '<Project />' | Set-Content (Join-Path $package 'Directory.Build.props')
    '<Project />' | Set-Content (Join-Path $package 'Directory.Packages.props')
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><LangVersion>latest</LangVersion>
    <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
    <AssemblyName>TSharpVision.Samples.TVDemo</AssemblyName><RootNamespace>TSharpVision.Samples.TVDemo</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
$($references -join "`n")
  </ItemGroup>
  <ItemGroup>
    <None Update="Help\tvdemo.hlp;Help\tvdemo.txt;TSharpVision.Samples.TVDemo.cfg" CopyToOutputDirectory="PreserveNewest" />
    <EmbeddedResource Include="Assets\TVDemo-*.png" LogicalName="%(Filename)%(Extension)" />
    <EmbeddedResource Include="Unicode\CharacterNames.txt.gz" LogicalName="TSharpVision.Samples.TVDemo.CharacterNames.txt.gz" />
  </ItemGroup>
</Project>
"@ | Set-Content (Join-Path $package 'TVDemo.Package.csproj')
    Invoke-Checked dotnet @('build', (Join-Path $package 'TVDemo.Package.csproj'), '-c', 'Release', '--artifacts-path', (Join-Path $out 'tvdemo-package-build'), '-nologo', '-v:q')
    $original = Join-Path $out 'tvdemo-package-build/bin/TVDemo.Package/release/TSharpVision.Samples.TVDemo.exe'
    if (!(Test-Path -LiteralPath $original)) { throw 'The package build of TVDemo is missing.' }
    $preparedTvDemo = New-PreparedTarget $original
    # The checked-in project with the prepared copy as its target and absolute scenario paths.
    $source = Join-Path $repo 'tests/fixtures/tvdemo'
    $project = Get-Content (Join-Path $source 'tvdemo.twproj') -Raw | ConvertFrom-Json
    $project.target = $preparedTvDemo; $project.outputRoot = Join-Path $out 'tvdemo-runs'
    $project.scenarioFiles = @($project.scenarioFiles | ForEach-Object { Join-Path $source $_ })
    $projectPath = Join-Path $out 'tvdemo.twproj'
    $project | ConvertTo-Json -Depth 6 | Set-Content $projectPath
    $variables.TSWB_TVDEMO_LOCAL = $local
    $variables.TSWB_TVDEMO_ORIGINAL = $original
    $variables.TSWB_DIAGNOSTICS_TVDEMO_TARGET = $preparedTvDemo
    $variables.TSWB_TVDEMO_TARGET = $preparedTvDemo
    $variables.TSW_TVDEMO_PROJECT = $projectPath
}
$lines = foreach ($name in $variables.Keys) {
    if (!(Test-Path -LiteralPath $variables[$name])) { throw "$name points to a missing path: $($variables[$name])" }
    "`$env:$name = '$([IO.Path]::GetFullPath($variables[$name]).Replace("'", "''"))'"
}
# Real SDL windows: a Windows desktop session.
if ($IsWindows) { $lines = @($lines) + '$env:TSW_PROXY_SDL_TEST = ''1''' }
$lines | Set-Content (Join-Path $out 'environment.ps1')
Write-Output "Test inputs are ready. Load them with: . '$(Join-Path $out 'environment.ps1')'"
