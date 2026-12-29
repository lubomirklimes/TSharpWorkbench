<#
.SYNOPSIS
Prepares a build of Workbench with unpublished TSharpVision packages from a local folder.

.DESCRIPTION
Writes artifacts/local-tsharpvision/{local.props,NuGet.Config}. Nothing changes until a build asks for it with
UseLocalTSharpVision=true (environment variable or -p:). TSharpVision packages then come only from a copy of the folder,
everything else from nuget.org, into a package folder of its own, so no older copy of the same version can be used. Run
the script again after every change of the packages. The committed lock files are neither read nor written in this mode. -Remove takes the preparation away.

When the version is published: set TSharpVisionVersion in Directory.Build.props, regenerate the lock files with
"dotnet restore TSharpWorkbench.slnx --force-evaluate" and the same for each project in diagnostics, and run
scripts/use-local-tsharpvision.ps1 -Remove.
.PARAMETER Feed
Folder with TSharpVision, TSharpVision.Drivers.Console, .Terminal and .SDL in one version.
.PARAMETER HashFile
Optional "sha256 *file" list; every package in the folder must be in it and match.
#>
[CmdletBinding(DefaultParameterSetName = 'Use')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Use')][string]$Feed,
    [Parameter(Mandatory, ParameterSetName = 'Use')][string]$Version,
    [Parameter(ParameterSetName = 'Use')][string]$HashFile = '',
    [Parameter(Mandatory, ParameterSetName = 'Remove')][switch]$Remove
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts/local-tsharpvision'
if ($Remove) { if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }; return }
$Feed = (Resolve-Path -LiteralPath $Feed).Path
if ("$Feed\".Replace('/', '\').StartsWith("$root\".Replace('/', '\'), [StringComparison]::OrdinalIgnoreCase)) { throw "The feed must be outside $root." }
foreach ($id in 'TSharpVision', 'TSharpVision.Drivers.Console', 'TSharpVision.Drivers.Terminal', 'TSharpVision.Drivers.SDL') {
    if (!(Test-Path -LiteralPath (Join-Path $Feed "$id.$Version.nupkg") -PathType Leaf)) { throw "$Feed has no $id $Version." }
}
if ($HashFile) {
    $expected = @{}
    foreach ($line in Get-Content -LiteralPath $HashFile) { if ($line -match '^([0-9a-fA-F]{64}) [ *](.+)$') { $expected[$Matches[2]] = $Matches[1] } }
    foreach ($package in Get-ChildItem -LiteralPath $Feed -Filter *.nupkg) {
        if (!$expected.ContainsKey($package.Name)) { throw "$($package.Name) is not in $HashFile." }
        if ((Get-FileHash -LiteralPath $package.FullName).Hash -ne $expected[$package.Name]) { throw "$($package.Name) differs from $HashFile." }
    }
}
if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
# The build uses this copy: a package that is replaced in the feed later has no effect until this script checks it.
$copy = Join-Path $root 'feed'
New-Item -ItemType Directory -Force $copy | Out-Null
Copy-Item (Join-Path $Feed '*.nupkg') -Destination $copy
function Escape([string]$Text) { [Security.SecurityElement]::Escape($Text) }
@"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local-tsharpvision" value="$(Escape $copy)" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local-tsharpvision"><package pattern="TSharpVision" /><package pattern="TSharpVision.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content -LiteralPath (Join-Path $root 'NuGet.Config')
@"
<Project>
  <PropertyGroup>
    <TSharpVisionVersion>$(Escape $Version)</TSharpVisionVersion>
    <RestoreConfigFile>$(Escape (Join-Path $root 'NuGet.Config'))</RestoreConfigFile>
    <RestorePackagesPath>$(Escape (Join-Path $root 'packages'))</RestorePackagesPath>
    <NuGetLockFilePath>$(Escape (Join-Path $root 'locks'))/`$(MSBuildProjectName).lock.json</NuGetLockFilePath>
  </PropertyGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $root 'local.props')
Write-Host "TSharpVision $Version from $Feed is prepared. Build with UseLocalTSharpVision=true."
