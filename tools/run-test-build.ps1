#Requires -Version 7
<#
.SYNOPSIS
  Rebuilds the Windows app (Native AOT) from the working tree into its own folder and starts it – to try a branch
  without touching an installed WolfMark.

.DESCRIPTION
  1. stops a test build still running from the output folder (its files could not be replaced otherwise)
  2. dotnet build (creates WolfMark.pri) and dotnet publish (Native AOT) into -OutDir
  3. starts WolfMark.exe from there

  By default the test build runs on your own notes. An instance of WolfMark that is already running on them takes
  the launch over (single instance) – the script says so and stops unless -CloseRunning is given. -Demo runs on
  generated demo data in a folder of its own instead: it never touches your notes and runs beside any other WolfMark.

.EXAMPLE
  pwsh tools/run-test-build.ps1                 # rebuild, run on your notes
  pwsh tools/run-test-build.ps1 -Demo           # rebuild, run on demo data (publish/test-demo)
  pwsh tools/run-test-build.ps1 -NoBuild -Demo  # only start what was built last time
  pwsh tools/run-test-build.ps1 -Smoke          # rebuild, then the smoke tests instead of starting the app
#>
[CmdletBinding()]
param(
    [ValidateSet('x64', 'arm64')] [string] $Arch = 'x64',
    # Where the build goes; publish/ is ignored by git.
    [string] $OutDir,
    # Run on demo data in this folder's sibling "test-demo" instead of your notes.
    [switch] $Demo,
    # Start the last build without building.
    [switch] $NoBuild,
    # Close a WolfMark that runs from another folder (an installed one) so that the test build gets the launch.
    [switch] $CloseRunning,
    # Run tools/smoke-windows.ps1 over the build instead of starting the app.
    [switch] $Smoke,
    # Where the smoke tests work (they empty it first). The folder is in the pictures they take – the status bar
    # shows the notes' path – so pictures for the README are taken in a temp folder (tools/release-screenshots.ps1).
    [string] $SmokeWorkDir,
    # Passed on to WolfMark.exe (a .md file, a wolfmark:// link, --trace-editor …).
    [Parameter(ValueFromRemainingArguments)] [string[]] $AppArgs
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$rid = "win-$Arch"
$platform = $Arch -eq 'arm64' ? 'ARM64' : 'x64'
if (-not $OutDir) { $OutDir = Join-Path $repo "publish/$rid-test" }
$OutDir = [System.IO.Path]::GetFullPath($OutDir)
$exe = Join-Path $OutDir 'WolfMark.exe'
$project = Join-Path $repo 'src/WolfMark.App'

function Get-WolfMark { @(Get-Process -Name 'WolfMark' -ErrorAction SilentlyContinue) }

function Stop-Gently([System.Diagnostics.Process] $process) {
    # The window's own close first: the app saves what is being written and leaves the tray.
    [void] $process.CloseMainWindow()
    if (-not $process.WaitForExit(4000)) {
        $process.Kill()
        [void] $process.WaitForExit(4000)
    }
}

# The test build still running: its exe and DLLs are locked.
$mine = Get-WolfMark | Where-Object { $_.Path -and $_.Path.StartsWith($OutDir, [System.StringComparison]::OrdinalIgnoreCase) }
if ($mine -and -not $NoBuild) {
    Write-Host "Stopping the test build that is running (pid $($mine.Id -join ', '))…"
    $mine | ForEach-Object { Stop-Gently $_ }
}

if (-not $NoBuild) {
    Push-Location $repo
    try {
        $branch = (git rev-parse --abbrev-ref HEAD 2>$null)
        Write-Host "Building $rid from '$branch' into $OutDir" -ForegroundColor Cyan
        # Build first: it creates WolfMark.pri, which the publish needs (README, Building from source).
        dotnet build $project -c Release -r $rid -p:Platform=$platform --nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
        dotnet publish $project -c Release -r $rid -p:Platform=$platform -o $OutDir --nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
    }
    finally {
        Pop-Location
    }
}

if (-not (Test-Path $exe)) { throw "No build at $exe – run without -NoBuild first." }

if ($Smoke) {
    if (-not $SmokeWorkDir) { $SmokeWorkDir = Join-Path $repo 'publish/smoke' }
    & (Join-Path $PSScriptRoot 'smoke-windows.ps1') -PublishDir $OutDir -WorkDir $SmokeWorkDir
    exit $LASTEXITCODE
}

$arguments = @()
if ($Demo) {
    $arguments += '--demo', (Join-Path (Split-Path $OutDir -Parent) 'test-demo')
}
else {
    # On your own notes another WolfMark would take this launch over and the test build would just exit.
    $others = Get-WolfMark | Where-Object { -not $_.Path -or -not $_.Path.StartsWith($OutDir, [System.StringComparison]::OrdinalIgnoreCase) }
    if ($others) {
        if (-not $CloseRunning) {
            Write-Warning "WolfMark is already running from $($others[0].Path) – it would take the launch over."
            Write-Warning 'Close it (tray icon → Exit), or run again with -CloseRunning, or with -Demo for demo data.'
            exit 1
        }

        Write-Host "Closing the running WolfMark (pid $($others.Id -join ', '))…"
        $others | ForEach-Object { Stop-Gently $_ }
    }
}

if ($AppArgs) { $arguments += $AppArgs }
# Start-Process joins the arguments with spaces and quotes nothing: a path with a space would be two arguments.
$arguments = @($arguments | ForEach-Object { $_ -match '\s' -and $_ -notmatch '^".*"$' ? "`"$_`"" : $_ })
Write-Host "Starting $exe $($arguments -join ' ')" -ForegroundColor Green
if ($arguments.Count -gt 0) {
    Start-Process -FilePath $exe -ArgumentList $arguments -WorkingDirectory $OutDir
}
else {
    Start-Process -FilePath $exe -WorkingDirectory $OutDir
}
