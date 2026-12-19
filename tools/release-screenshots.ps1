#Requires -Version 7
<#
.SYNOPSIS
  For a release: rebuilds the Windows app, runs the smoke tests and collects the pictures they take.

.DESCRIPTION
  One command before a release (run it from anywhere, it finds the repository itself):

    pwsh tools/release-screenshots.ps1

  1. rebuilds the app (Native AOT) from the working tree into publish/win-<arch>-test (tools/run-test-build.ps1)
  2. runs every check of tools/smoke-windows.ps1 over it, in a folder under %TEMP% – the pictures show the path of
     the notes in the status bar, and that must not be a folder of this machine's projects
  3. copies the pictures, the two exported PDFs and the report of the checks into publish/release-screenshots
     (emptied first; publish/ is ignored by git)

  Nothing in docs/screenshots is touched: the pictures are looked through first and then copied there.
  Leave the keyboard and mouse alone while it runs (a minute or two after the build): the app's windows come to the
  front to be photographed.
#>
[CmdletBinding()]
param(
    [ValidateSet('x64', 'arm64')] [string] $Arch = 'x64',
    # Take the pictures of the last build without building.
    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$work = Join-Path ([IO.Path]::GetTempPath()) 'WolfMarkShots'   # the smoke tests empty it before they start
$target = Join-Path $repo 'publish/release-screenshots'
$report = Join-Path $target 'smoke.txt'

if (Test-Path $target) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory $target | Out-Null

$build = @{ Arch = $Arch; Smoke = $true; SmokeWorkDir = $work }
if ($NoBuild) { $build.NoBuild = $true }
# The script's own output (build, PASS/FAIL lines) is shown and kept: the report goes with the pictures.
& (Join-Path $PSScriptRoot 'run-test-build.ps1') @build *>&1 | Tee-Object -FilePath $report
$smokeExit = $LASTEXITCODE

$shots = Join-Path $work 'screenshots'
$files = @(Get-ChildItem $shots -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.png', '.pdf' })
$files | Copy-Item -Destination $target

$branch = (git -C $repo rev-parse --abbrev-ref HEAD 2>$null)
$commit = (git -C $repo rev-parse --short HEAD 2>$null)
$dirty = (git -C $repo status --porcelain 2>$null) ? ' + uncommitted changes' : ''
@(
    ''
    "Taken $(Get-Date -Format 'yyyy-MM-dd HH:mm') from $branch @ $commit$dirty ($Arch), smoke exit code $smokeExit"
    "Files: $(($files.Name | Sort-Object) -join ', ')"
) | Add-Content $report

Write-Host ''
if ($files.Count -eq 0) {
    Write-Warning "No pictures were taken – see $report"
    exit 1
}

Write-Host "$($files.Count) files in $target" -ForegroundColor Green
if ($smokeExit -ne 0) { Write-Warning "The smoke tests reported failures (exit code $smokeExit) – see $report" }
exit $smokeExit
