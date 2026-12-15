#Requires -Version 7
<#
.SYNOPSIS
  Smoke test of the published Windows app (Native AOT): runs the real WolfMark.exe on isolated demo data.

.DESCRIPTION
  Checks what otherwise needs a manual check on Windows:
    deps        M0-02  every DLL the binaries import is in the output or part of Windows (no .NET, no VC++ redist)
    screenshots M10-04 --screenshots renders the README images and exits (they are kept in <WorkDir>\screenshots)
    instance    M0-05  a second launch on the same data hands over to the first and exits; other data = own instance
    files       M8-08  a .md file as argument: outside the notes its own window (also handed over by a second
                       launch, never twice), inside the notes the main editor – the registry is not touched
    quicknote   M8-01  --quick-note: a later launch opens the quick note window in the running app (once, however
                       often it is asked for), a first launch with it starts the app with that window
    links       M8-03  wolfmark:// links on the command line (what the protocol and the jump list run): a later
                       launch hands its link to the running app, a first launch opens it – the registry is not touched
    external    M11-01 the open note changed by another program is reloaded (twice: the watcher keeps working) and
                       the app does not write its own version back
    recovery    M11-04/05 a damaged settings.json is kept as a copy and the app starts on defaults; an index that
                       cannot be opened is logged and the window still comes up
    startup     M4-09  process start to typing (last note loaded, editor focused), median of 3 warm starts on
                       existing demo data, against -StartupBudgetMs (600 = the acceptance criterion, ADR 0011)

  Runs in CI after the AOT publish and locally:
    dotnet publish src/WolfMark.App -c Release -r win-x64 -p:Platform=x64 -o publish/win-x64
    pwsh tools/smoke-windows.ps1 -PublishDir publish/win-x64

  Never touches the real notes: every launch gets its own --demo folder under -WorkDir.
  In GitHub Actions failures become annotations and a step summary. Exit code 1 when a check failed.
#>
param(
    [Parameter(Mandatory)] [string] $PublishDir,
    [string] $WorkDir = (Join-Path ([IO.Path]::GetTempPath()) "wolfmark-smoke"),
    # "startup,files" or startup, files – run as a script file (pwsh tools/smoke-windows.ps1 …) a list arrives as one string.
    [string[]] $Checks = @('deps', 'screenshots', 'instance', 'files', 'quicknote', 'links', 'external', 'recovery', 'startup'),
    [int] $StartupBudgetMs = 600,
    # A/B: alternate 3 starts with WOLFMARK_EXPERIMENT=<name> and 3 without (StartupExperiment in the app).
    [string] $StartupExperiment
)

$ErrorActionPreference = 'Stop'
$known = 'deps', 'screenshots', 'instance', 'files', 'quicknote', 'links', 'external', 'recovery', 'startup'
$Checks = @($Checks | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$unknown = @($Checks | Where-Object { $known -notcontains $_ })
if ($unknown) { throw "Unknown check(s): $($unknown -join ', '). Known: $($known -join ', ')" }
$PublishDir = (Resolve-Path $PublishDir).Path
# Absolute: the app runs with WorkDir as its current folder and would resolve a relative --demo path against it.
$WorkDir = [IO.Path]::GetFullPath($WorkDir, (Get-Location).Path)
$exe = Join-Path $PublishDir 'WolfMark.exe'
if (-not (Test-Path $exe)) { throw "WolfMark.exe not found in $PublishDir" }
if (Test-Path $WorkDir) { Remove-Item $WorkDir -Recurse -Force }
New-Item -ItemType Directory $WorkDir | Out-Null

$script:results = [System.Collections.Generic.List[object]]::new()
$inCi = [bool]$env:GITHUB_ACTIONS

function Report([string] $check, [bool] $ok, [string] $detail) {
    $script:results.Add([pscustomobject]@{ Check = $check; Ok = $ok; Detail = $detail })
    if ($ok) {
        Write-Host "PASS $check – $detail" -ForegroundColor Green
    }
    else {
        Write-Host "FAIL $check – $detail" -ForegroundColor Red
        if ($inCi) {
            $msg = $detail.Replace('%', '%25').Replace("`r", '%0D').Replace("`n", '%0A')
            $title = "Smoke test – $check".Replace('%', '%25').Replace(':', '%3A').Replace(',', '%2C')
            Write-Host "::error title=${title}::${msg}"
        }
    }
}

function Get-Log([string] $demoDir) {
    $logs = Join-Path $demoDir 'local\logs'
    if (-not (Test-Path $logs)) { return '' }
    (Get-ChildItem $logs -Filter 'wolfmark-*.log' | Get-Content -Raw) -join "`n"
}

function Get-Problems([string] $log) {
    # Critical = unhandled exceptions (App.LogFatal); errors are worth seeing too.
    ($log -split "`n" | Where-Object { $_ -match '\[(CRT|ERR)\]' }) -join "`n"
}

function Start-WolfMark([string[]] $arguments) {
    # Start-Process joins the arguments with spaces as they are: quote them (paths with spaces).
    $quoted = $arguments | ForEach-Object { '"' + $_ + '"' }
    Start-Process -FilePath $exe -ArgumentList $quoted -PassThru -WorkingDirectory $WorkDir
}

function Wait-Window([System.Diagnostics.Process] $process, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) { return $false }
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

# Visible top-level window titles of a process (Process.MainWindowTitle knows only one window).
if (-not ('WolfMarkSmokeWindows' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class WolfMarkSmokeWindows
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    public static string[] Titles(int processId)
    {
        var titles = new List<string>();
        EnumWindows((hwnd, _) =>
        {
            uint owner;
            GetWindowThreadProcessId(hwnd, out owner);
            if (owner == (uint)processId && IsWindowVisible(hwnd))
            {
                var text = new StringBuilder(512);
                if (GetWindowText(hwnd, text, text.Capacity) > 0)
                {
                    titles.Add(text.ToString());
                }
            }

            return true;
        }, IntPtr.Zero);
        return titles.ToArray();
    }
}
'@
}

# Windows of the process for this file: the external window's title is "<file name> – WolfMark" ("• " when unsaved).
function Get-FileWindows([System.Diagnostics.Process] $process, [string] $fileName) {
    @([WolfMarkSmokeWindows]::Titles($process.Id) | Where-Object { $_.TrimStart('•', ' ').StartsWith("$fileName ", [StringComparison]::OrdinalIgnoreCase) })
}

function Wait-FileWindow([System.Diagnostics.Process] $process, [string] $fileName, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) { return $false }
        if ((Get-FileWindows $process $fileName).Count -gt 0) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

function Stop-WolfMark([System.Diagnostics.Process[]] $processes) {
    foreach ($p in $processes) {
        if ($p -and -not $p.HasExited) {
            $p.Kill($true)
            $p.WaitForExit(10000) | Out-Null
        }
    }
}

# ---------------------------------------------------------------------------------------------------------------
# deps (M0-02): a clean Windows has no .NET and no VC++ redistributable. The runner has both, so instead of
# hoping the launch fails, the imports of every binary are checked against the output and Windows itself.
# ---------------------------------------------------------------------------------------------------------------
function Test-Dependencies {
    $forbidden = 'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll', 'clrjit.dll'
    $present = Get-ChildItem $PublishDir -Recurse -File | Where-Object { $forbidden -contains $_.Name.ToLowerInvariant() }
    Report 'deps: no .NET runtime' ($present.Count -eq 0) $(if ($present) { "runtime files in output: $($present.Name -join ', ')" } else { 'self-contained Native AOT, no runtime files' })

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $dumpbin = if (Test-Path $vswhere) {
        # The same query the Native AOT build uses to find the linker (Microsoft.NETCore.Native.Windows.targets):
        # without -prerelease/-requires a newer instance without C++ (or an Insiders one with it) is missed.
        & $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 `
            -find 'VC\Tools\MSVC\**\bin\Hostx64\x64\dumpbin.exe' | Select-Object -First 1
    }
    if (-not $dumpbin) {
        Report 'deps: imports' $true 'skipped – dumpbin (Visual Studio C++ tools) not found'
        return
    }

    $binaries = Get-ChildItem $PublishDir -Recurse -File -Include '*.exe', '*.dll'
    $shipped = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $binaries | ForEach-Object { [void]$shipped.Add($_.Name) }
    $system32 = Join-Path $env:windir 'System32'
    # Present on the runner and on developer machines, but not part of a clean Windows.
    $redistributable = '^(vcruntime\d+.*|msvcp\d+.*|concrt\d+|vccorlib\d+|vcomp\d+|mfc\d+.*|ucrtbased|msvcr\d+.*)\.dll$'

    $missing = [System.Collections.Generic.List[string]]::new()
    foreach ($binary in $binaries) {
        $output = & $dumpbin /nologo /dependents $binary.FullName 2>$null
        if ($LASTEXITCODE -ne 0) { continue } # not a PE image (e.g. a resource-only .dll is still PE; others skip)
        foreach ($line in $output) {
            $name = $line.Trim()
            if ($name -notmatch '^[\w.\-]+\.dll$') { continue }
            if ($shipped.Contains($name)) { continue }
            if ($name -match '^(api|ext)-ms-') { continue }
            if ($name -notmatch $redistributable -and (Test-Path (Join-Path $system32 $name))) { continue }
            $missing.Add("$($binary.Name) → $name")
        }
    }

    $missing = $missing | Sort-Object -Unique
    Report 'deps: imports' ($missing.Count -eq 0) $(if ($missing) { "not in the output and not part of Windows:`n$($missing -join "`n")" } else { "$($binaries.Count) binaries, every import resolved" })
}

# ---------------------------------------------------------------------------------------------------------------
# screenshots (M10-04): also proves the AOT binary starts, shows and renders the main window on demo data.
# ---------------------------------------------------------------------------------------------------------------
function Test-Screenshots {
    $demo = Join-Path $WorkDir 'demo-screenshots'
    $shots = Join-Path $WorkDir 'screenshots'
    $p = Start-WolfMark @('--demo', $demo, '--screenshots', $shots)
    if (-not $p.WaitForExit(240000)) {
        Stop-WolfMark $p
        Report 'screenshots' $false "did not finish within 4 minutes`n$(Get-Problems (Get-Log $demo))"
        return
    }

    $expected = 'main-light.png', 'raw-mode.png', 'calendar-month.png', 'open-tasks.png', 'day-page.png', 'search.png', 'full-view.png'
    $files = @(Get-ChildItem $shots -Filter '*.png' -ErrorAction SilentlyContinue)
    $absent = $expected | Where-Object { $files.Name -notcontains $_ }
    # A blank (single-colour) 1440×960 PNG compresses to a few kB; a real window is far bigger.
    $blank = $files | Where-Object { $_.Length -lt 20KB } | ForEach-Object { "$($_.Name) ($([int]($_.Length / 1KB)) kB)" }
    $problems = Get-Problems (Get-Log $demo)

    $ok = (-not $absent) -and (-not $blank) -and (-not $problems)
    $detail = if ($ok) { "$($files.Count) images: $($files.Name -join ', ')" } else {
        @(
            $(if ($absent) { "missing: $($absent -join ', ')" })
            $(if ($blank) { "suspiciously small: $($blank -join ', ')" })
            $(if ($problems) { "log:`n$problems" })
        ) -join "`n"
    }
    Report 'screenshots' $ok $detail
}

# ---------------------------------------------------------------------------------------------------------------
# instance (M0-05): one process per data folder; a later launch redirects its activation and exits.
# ---------------------------------------------------------------------------------------------------------------
function Test-SingleInstance {
    $demo = Join-Path $WorkDir 'demo-instance'
    $other = Join-Path $WorkDir 'demo-instance-other'
    $first = $null; $second = $null; $third = $null
    try {
        $first = Start-WolfMark @('--demo', $demo)
        if (-not (Wait-Window $first 90)) {
            Report 'instance: first launch shows a window' $false "no main window within 90 s (exited: $($first.HasExited))`n$(Get-Problems (Get-Log $demo))"
            return
        }
        Report 'instance: first launch shows a window' $true "pid $($first.Id)"

        $second = Start-WolfMark @('--demo', $demo)
        $exited = $second.WaitForExit(30000)
        Start-Sleep -Seconds 1 # the redirected activation is logged by the first process
        $redirected = (Get-Log $demo) -match 'Activation redirected from another launch'
        $ok = $exited -and $second.ExitCode -eq 0 -and -not $first.HasExited -and $redirected
        Report 'instance: second launch hands over and exits' $ok `
            "second exited: $exited$(if ($exited) { " (code $($second.ExitCode))" }), first still running: $(-not $first.HasExited), redirect logged by the first: $redirected"

        # Other data folder (e.g. demo next to the real notes) = its own instance.
        $third = Start-WolfMark @('--demo', $other)
        $ok = Wait-Window $third 90
        Report 'instance: other data folder runs separately' $ok $(if ($ok) { "pid $($third.Id) next to pid $($first.Id)" } else { "no own window (exited: $($third.HasExited))" })

        $problems = (Get-Problems (Get-Log $demo)), (Get-Problems (Get-Log $other)) | Where-Object { $_ }
        Report 'instance: no errors logged' (-not $problems) $(if ($problems) { $problems -join "`n" } else { 'clean logs' })
    }
    finally {
        Stop-WolfMark @($first, $second, $third)
    }
}

# ---------------------------------------------------------------------------------------------------------------
# files (M8-08): what Explorer does once WolfMark is the .md editor – start it with the file. The registration
# itself (HKCU, Settings → Windows) is left alone: a smoke test must not change the machine.
# ---------------------------------------------------------------------------------------------------------------
function Test-OpenFiles {
    $demo = Join-Path $WorkDir 'demo-files'
    $outside = Join-Path $WorkDir 'outside'
    New-Item -ItemType Directory $outside -Force | Out-Null
    $one = Join-Path $outside 'outside-one.md'
    $two = Join-Path $outside 'outside-two.md'
    Set-Content $one "# Outside one`n`nA README somewhere in a repository." -Encoding utf8
    Set-Content $two "# Outside two" -Encoding utf8
    $main = $null
    $launches = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()
    try {
        $main = Start-WolfMark @('--demo', $demo, $one)
        $ok = Wait-FileWindow $main 'outside-one.md' 90
        Report 'files: file outside the notes opens its own window' $ok `
            $(if ($ok) { "windows: $([WolfMarkSmokeWindows]::Titles($main.Id) -join ' | ')" } else { "no window for outside-one.md (exited: $($main.HasExited))`n$(Get-Problems (Get-Log $demo))" })
        if (-not $ok) { return }

        # Explorer opening another file while the app runs: the second process hands it over and exits.
        $p = Start-WolfMark @('--demo', $demo, $two); $launches.Add($p)
        $exited = $p.WaitForExit(30000)
        $opened = Wait-FileWindow $main 'outside-two.md' 30
        $logged = (Get-Log $demo) -match 'Activation redirected from another launch \(with file: True\)'
        Report 'files: second launch opens its file in the running app' ($exited -and $opened -and $logged) `
            "second exited: $exited, window in the first: $opened, redirect with file logged: $logged"

        # The same file again: the existing window comes forward, no second one.
        $p = Start-WolfMark @('--demo', $demo, $two); $launches.Add($p)
        $exited = $p.WaitForExit(30000)
        Start-Sleep -Seconds 2
        $count = (Get-FileWindows $main 'outside-two.md').Count
        Report 'files: the same file again reuses its window' ($exited -and $count -eq 1) "second exited: $exited, windows for outside-two.md: $count"

        # A note of the notes tree opens in the main editor, not in a window of its own.
        $note = Get-ChildItem (Join-Path $demo 'notes') -Recurse -Filter '*.md' | Where-Object { $_.FullName -notmatch '\\\.wolfmark\\' } | Select-Object -First 1
        $p = Start-WolfMark @('--demo', $demo, $note.FullName); $launches.Add($p)
        $exited = $p.WaitForExit(30000)
        Start-Sleep -Seconds 2
        $own = (Get-FileWindows $main $note.Name).Count
        Report 'files: a note of the notes tree opens in the main editor' ($exited -and $own -eq 0 -and -not $main.HasExited) `
            "$($note.Name): second exited: $exited, own windows: $own, app running: $(-not $main.HasExited)"

        $problems = Get-Problems (Get-Log $demo)
        Report 'files: no errors logged' (-not $problems) $(if ($problems) { $problems } else { 'clean log' })
    }
    finally {
        Stop-WolfMark (@($main) + $launches.ToArray())
    }
}

# ---------------------------------------------------------------------------------------------------------------
# startup (M4-09): the app logs "Ready to type <n> ms after the process started (first frame <m> ms)".
# ---------------------------------------------------------------------------------------------------------------
# ---------------------------------------------------------------------------------------------------------------
# quicknote (M8-01): what the global shortcut and --quick-note do – the shortcut itself is not pressed (demo mode
# does not register it, so a smoke test never takes it from the user's running WolfMark).
# ---------------------------------------------------------------------------------------------------------------
function Get-QuickNoteWindows([System.Diagnostics.Process] $process) {
    @([WolfMarkSmokeWindows]::Titles($process.Id) | Where-Object { $_ -match '^(Quick note|Rýchla poznámka) – WolfMark$' })
}

function Wait-QuickNoteWindow([System.Diagnostics.Process] $process, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) { return $false }
        if ((Get-QuickNoteWindows $process).Count -gt 0) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

function Test-QuickNote {
    $demo = Join-Path $WorkDir 'demo-quicknote'
    $first = Join-Path $WorkDir 'demo-quicknote-first'
    $main = $null; $second = $null; $third = $null; $direct = $null
    try {
        $main = Start-WolfMark @('--demo', $demo)
        if (-not (Wait-Window $main 90)) {
            Report 'quicknote: a later launch opens it in the running app' $false "no main window within 90 s (exited: $($main.HasExited))"
            return
        }

        $second = Start-WolfMark @('--demo', $demo, '--quick-note')
        $exited = $second.WaitForExit(30000)
        $shown = Wait-QuickNoteWindow $main 30
        Start-Sleep -Seconds 1
        $logged = (Get-Log $demo) -match 'Quick note shown'
        Report 'quicknote: a later launch opens it in the running app' ($exited -and $shown -and $logged) `
            "second exited: $exited, window: $shown, logged: $logged; windows: $([WolfMarkSmokeWindows]::Titles($main.Id) -join ' | ')"

        $third = Start-WolfMark @('--demo', $demo, '--quick-note')
        $exited = $third.WaitForExit(30000)
        Start-Sleep -Seconds 2
        $count = (Get-QuickNoteWindows $main).Count
        Report 'quicknote: asked again, the same window' ($exited -and $count -eq 1) "second exited: $exited, quick note windows: $count"

        $problems = Get-Problems (Get-Log $demo)
        Report 'quicknote: no errors logged' (-not $problems) $(if ($problems) { $problems -join "`n" } else { 'clean log' })

        $direct = Start-WolfMark @('--demo', $first, '--quick-note')
        $ok = Wait-QuickNoteWindow $direct 90
        Report 'quicknote: a first launch with it starts the app with the window' $ok "windows: $(if (-not $direct.HasExited) { [WolfMarkSmokeWindows]::Titles($direct.Id) -join ' | ' } else { 'exited' })"
    }
    finally {
        Stop-WolfMark @($main, $second, $third, $direct)
    }
}

# ---------------------------------------------------------------------------------------------------------------
# links (M8-03): what the wolfmark:// protocol and the jump list run – the exe with a link. The protocol
# registration (HKCU, Settings) and the jump list itself are left alone: a smoke test must not change the machine.
# ---------------------------------------------------------------------------------------------------------------
function Wait-Log([string] $demoDir, [string] $pattern, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ((Get-Log $demoDir) -match $pattern) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

function Test-Links {
    $demo = Join-Path $WorkDir 'demo-links'
    $first = Join-Path $WorkDir 'demo-links-first'
    $main = $null; $direct = $null; $others = @()
    try {
        $main = Start-WolfMark @('--demo', $demo)
        if (-not (Wait-Window $main 90)) {
            Report 'links: a later launch hands its link over' $false "no main window within 90 s (exited: $($main.HasExited))"
            return
        }

        $note = Get-ChildItem (Join-Path $demo 'notes') -Recurse -Filter '*.md' | Where-Object { $_.FullName -notmatch '\\\.wolfmark\\' } | Select-Object -First 1
        $rel = [IO.Path]::GetRelativePath((Join-Path $demo 'notes'), $note.FullName).Replace('\', '/') -replace '\.md$', ''
        foreach ($case in @(
                @('wolfmark://day/2026-11-10', 'Day'),
                @('wolfmark://search?q=release', 'Search'),
                @("wolfmark://note/$rel", 'Note'),
                @('wolfmark://today', 'Today'))) {
            $p = Start-WolfMark @('--demo', $demo, $case[0])
            $others += $p
            $exited = $p.WaitForExit(30000)
            $opened = Wait-Log $demo "Link opened: $($case[1])" 10
            Report "links: $($case[0]) in the running app" ($exited -and $opened) "second exited: $exited, opened: $opened"
        }

        $problems = Get-Problems (Get-Log $demo)
        Report 'links: no errors logged' (-not $problems) $(if ($problems) { $problems -join "`n" } else { 'clean log' })

        $direct = Start-WolfMark @('--demo', $first, 'wolfmark://today')
        $ok = Wait-Log $first 'Link opened: Today' 90
        Report 'links: a first launch opens its link' $ok $(if ($ok) { 'Link opened: Today' } else { "not logged (exited: $($direct.HasExited))" })
    }
    finally {
        Stop-WolfMark (@($main, $direct) + $others)
    }
}

# ---------------------------------------------------------------------------------------------------------------
# external (M11-01): another program (OneDrive, an editor) changes the note that is open. Without unsaved edits the
# app loads it – and must not save its own older text over it. Typing into the editor is not simulated; the case
# with unsaved edits is covered by ExternalChangeTests.
# ---------------------------------------------------------------------------------------------------------------
function Get-ReloadCount([string] $demoDir) {
    [regex]::Matches((Get-Log $demoDir), 'Changed on disk: .* reloaded').Count
}

function Wait-Reloads([string] $demoDir, [int] $count, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ((Get-ReloadCount $demoDir) -ge $count) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

function Test-External {
    $demo = Join-Path $WorkDir 'demo-external'
    $main = $null
    try {
        $main = Start-WolfMark @('--demo', $demo)
        if (-not ((Wait-Window $main 90) -and (Wait-Log $demo 'Ready to type' 90))) {
            Report 'external: a change by another program is loaded' $false "not ready within 90 s (exited: $($main.HasExited))`n$(Get-Problems (Get-Log $demo))"
            return
        }

        # The note the demo starts on (settings.json, written before the window shows).
        $settings = Get-Content (Join-Path $demo 'local\settings.json') -Raw
        $rel = if ($settings -match '"lastNotePath":\s*"([^"]+)"') { $Matches[1] } else { $null }
        $note = if ($rel) { Join-Path (Join-Path $demo 'notes') $rel.Replace('/', '\') } else { $null }
        if (-not $note -or -not (Test-Path $note)) {
            Report 'external: a change by another program is loaded' $false "no open note in settings.json (lastNotePath: '$rel')"
            return
        }

        Start-Sleep -Seconds 2 # the first index scan and the watcher are up after the window
        Set-Content $note "# Changed outside`n`nby another program, 1" -Encoding utf8 -NoNewline
        $ok = Wait-Reloads $demo 1 20
        Report 'external: a change by another program is loaded' $ok "$rel, reloads logged: $(Get-ReloadCount $demo)"

        $text = "# Changed outside`n`nby another program, 2"
        Set-Content $note $text -Encoding utf8 -NoNewline
        $ok = Wait-Reloads $demo 2 20
        Report 'external: a second change is loaded too' $ok "reloads logged: $(Get-ReloadCount $demo)"

        Start-Sleep -Seconds 2 # longer than the autosave delay
        $onDisk = Get-Content $note -Raw
        Report "external: the app leaves the other program's text alone" (($onDisk -ceq $text) -and -not $main.HasExited) `
            "app running: $(-not $main.HasExited), file: $($onDisk.Replace("`n", '~'))"

        $problems = Get-Problems (Get-Log $demo)
        Report 'external: no errors logged' (-not $problems) $(if ($problems) { $problems } else { 'clean log' })
    }
    finally {
        Stop-WolfMark @($main)
    }
}

# ---------------------------------------------------------------------------------------------------------------
# recovery (M11-04, M11-05): starts that go wrong. A damaged settings.json must not be lost (a copy stays next to
# it) and must not stop the app; an index that cannot be opened is logged and the window still comes up (it shows
# the reason – the notice itself is not read here).
# ---------------------------------------------------------------------------------------------------------------
function Test-Recovery {
    $demo = Join-Path $WorkDir 'demo-recovery'
    $blocked = Join-Path $WorkDir 'demo-recovery-index'
    $first = $null; $second = $null; $third = $null
    try {
        $first = Start-WolfMark @('--demo', $demo)
        if (-not ((Wait-Window $first 90) -and (Wait-Log $demo 'Ready to type' 90))) {
            Report 'recovery: damaged settings.json – the app starts and keeps a copy' $false "the first start was not ready within 90 s (exited: $($first.HasExited))"
            return
        }

        Stop-WolfMark @($first)
        Start-Sleep -Milliseconds 500 # let the killed process release its files
        $local = Join-Path $demo 'local'
        Set-Content (Join-Path $local 'settings.json') '{ "rootDirectory": "C:/somewhere", <<<<<<< broken' -Encoding utf8 -NoNewline
        $before = @(Get-ReadyTimes $demo).Count

        $second = Start-WolfMark @('--demo', $demo)
        $deadline = (Get-Date).AddSeconds(90)
        while (@(Get-ReadyTimes $demo).Count -le $before -and -not $second.HasExited -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 200
        }
        $started = @(Get-ReadyTimes $demo).Count -gt $before -and -not $second.HasExited
        $copy = Get-ChildItem $local -Filter 'settings.broken-*.json' -ErrorAction SilentlyContinue | Select-Object -First 1
        $kept = [bool]($copy -and ((Get-Content $copy.FullName -Raw) -match '<<<<<<< broken'))
        $logged = (Get-Log $demo) -match 'is invalid – using defaults'
        Report 'recovery: damaged settings.json – the app starts and keeps a copy' ($started -and $kept -and $logged) `
            "started: $started, copy: $(if ($copy) { $copy.Name } else { 'none' }) (original content: $kept), logged: $logged"
        $problems = Get-Problems (Get-Log $demo)
        Report 'recovery: damaged settings.json – no errors logged' (-not $problems) $(if ($problems) { $problems } else { 'clean log' })

        # A folder (with content, so it cannot be replaced) where index.db belongs.
        New-Item -ItemType Directory (Join-Path $blocked 'local\index.db\blocked') -Force | Out-Null
        $third = Start-WolfMark @('--demo', $blocked)
        $window = Wait-Window $third 90
        $failure = Wait-Log $blocked 'Background task startup failed' 60
        Start-Sleep -Seconds 2
        Report 'recovery: an index that cannot be opened – logged, the window is there' ($window -and $failure -and -not $third.HasExited) `
            "failure logged: $failure, main window: $window, app running: $(-not $third.HasExited)"
    }
    finally {
        Stop-WolfMark @($first, $second, $third)
    }
}

function Get-ReadyTimes([string] $demoDir) {
    [regex]::Matches((Get-Log $demoDir), 'Ready to type (\d+) ms after the process started \(first frame (\d+) ms\)') |
        ForEach-Object { [pscustomobject]@{ Ready = [int]$_.Groups[1].Value; FirstFrame = [int]$_.Groups[2].Value } }
}

function Test-Startup {
    $demo = Join-Path $WorkDir 'demo-startup'
    $times = [System.Collections.Generic.List[object]]::new()
    $withExperiment = [System.Collections.Generic.List[object]]::new()
    $runs = if ($StartupExperiment) { 6 } else { 3 }
    # Start 0 creates the demo notes and the index – not measured; then starts on existing data
    # (with -StartupExperiment every second one with the experiment on).
    for ($run = 0; $run -le $runs; $run++) {
        $before = @(Get-ReadyTimes $demo).Count
        $experiment = $StartupExperiment -and $run -gt 0 -and $run % 2 -eq 0
        $env:WOLFMARK_EXPERIMENT = if ($experiment) { $StartupExperiment } else { $null }
        $p = Start-WolfMark @('--demo', $demo)
        $env:WOLFMARK_EXPERIMENT = $null
        try {
            $deadline = (Get-Date).AddSeconds(90)
            while (@(Get-ReadyTimes $demo).Count -le $before -and -not $p.HasExited -and (Get-Date) -lt $deadline) {
                Start-Sleep -Milliseconds 100
            }
        }
        finally {
            Stop-WolfMark @($p)
        }

        $all = @(Get-ReadyTimes $demo)
        if ($all.Count -le $before) {
            Report 'startup: ready to type' $false "start $run logged no 'Ready to type' (exited: $($p.HasExited))`n$(Get-Problems (Get-Log $demo))"
            return
        }

        if ($run -gt 0) { if ($experiment) { $withExperiment.Add($all[-1]) } else { $times.Add($all[-1]) } }
        Start-Sleep -Milliseconds 500 # let the killed process release its files
    }

    $median = ($times | Sort-Object Ready)[1]
    $list = ($times | ForEach-Object { "$($_.Ready) ms (first frame $($_.FirstFrame) ms)" }) -join ', '
    # Where the time goes (logged since 2026-11-16): Main, OnLaunched, data and index open, window built, activated, first frame.
    $phases = @([regex]::Matches((Get-Log $demo), 'Startup \(ms since the process started\): ([^\r\n]+)') | Select-Object -Last 3 |
        ForEach-Object { $_.Groups[1].Value })
    Report 'startup: ready to type' ($median.Ready -le $StartupBudgetMs) "median $($median.Ready) ms, budget $StartupBudgetMs ms – $list$(if ($phases -and -not $StartupExperiment) { "`n" + ($phases -join "`n") })"
    if ($StartupExperiment) {
        $exMedian = ($withExperiment | Sort-Object Ready)[1]
        $exList = ($withExperiment | ForEach-Object { "$($_.Ready) ms (first frame $($_.FirstFrame) ms)" }) -join ', '
        $delta = $exMedian.Ready - $median.Ready
        Report "startup: experiment $StartupExperiment" ($delta -lt 0) "median $($exMedian.Ready) ms vs $($median.Ready) ms without ($(if ($delta -le 0) { $delta } else { "+$delta" }) ms) – $exList"
    }
}

if ($Checks -contains 'deps') { Test-Dependencies }
if ($Checks -contains 'screenshots') { Test-Screenshots }
if ($Checks -contains 'instance') { Test-SingleInstance }
if ($Checks -contains 'files') { Test-OpenFiles }
if ($Checks -contains 'quicknote') { Test-QuickNote }
if ($Checks -contains 'links') { Test-Links }
if ($Checks -contains 'external') { Test-External }
if ($Checks -contains 'recovery') { Test-Recovery }
if ($Checks -contains 'startup') { Test-Startup }

$failed = @($script:results | Where-Object { -not $_.Ok })
if ($env:GITHUB_STEP_SUMMARY) {
    $lines = @('### Windows smoke test', '', '| | Check | Detail |', '|---|---|---|')
    foreach ($r in $script:results) {
        $lines += "| $(if ($r.Ok) { '✅' } else { '❌' }) | $($r.Check) | $($r.Detail.Replace("`n", '<br>').Replace('|', '\|')) |"
    }
    $lines -join "`n" | Out-File $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8
}

Write-Host ''
Write-Host "$($script:results.Count - $failed.Count)/$($script:results.Count) checks passed; work folder: $WorkDir"
exit $(if ($failed.Count) { 1 } else { 0 })
