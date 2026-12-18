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
    editor      M4-12  the editor through UI Automation, as a screen reader meets it: found by its id, its text is
                       the text of the file, moving by lines, selecting, rectangles inside the editor, and text set
                       by the client is saved like typed text (the one check that "types")
    editorperf  M4-12  NOT run by default – it sends real key presses to the app's window, so leave the keyboard
                       alone meanwhile: typing latency (--trace-editor, key to frame) in a 5 000-line note without
                       any UI Automation client and with one that listens and asks after every key, against
                       -AutomationBudgetMs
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
    [string[]] $Checks = @('deps', 'screenshots', 'instance', 'files', 'quicknote', 'links', 'external', 'recovery', 'editor', 'startup'),
    [int] $StartupBudgetMs = 600,
    # Measured starts (per variant with -StartupExperiment). 3 tells "within the budget"; a difference of 20 ms
    # between two variants needs 15 or more – single starts differ by more than that.
    [int] $StartupRuns = 3,
    # editorperf: how much later (median key to frame, ms) a key may show with a UI Automation client than without.
    [double] $AutomationBudgetMs = 8,
    # A/B: alternate 3 starts with WOLFMARK_EXPERIMENT=<name> and 3 without (StartupExperiment in the app).
    [string] $StartupExperiment
)

$ErrorActionPreference = 'Stop'
$known = 'deps', 'screenshots', 'instance', 'files', 'quicknote', 'links', 'external', 'recovery', 'editor', 'editorperf', 'startup'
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

    $expected = 'main-light.png', 'raw-mode.png', 'calendar-month.png', 'open-tasks.png', 'day-page.png', 'search.png', 'full-view.png', 'templates.png', 'template-editor.png'
    $files = @(Get-ChildItem $shots -Filter '*.png' -ErrorAction SilentlyContinue)
    $absent = @($expected | Where-Object { $files.Name -notcontains $_ })
    # The export of the day page and of a note (M9-06): written with the app's own fonts.
    foreach ($pdf in 'day-page.pdf', 'note.pdf') {
        $path = Join-Path $shots $pdf
        $isPdf = (Test-Path $path) -and ((Get-Item $path).Length -gt 20KB) -and
            ([System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($path), 0, 5) -eq '%PDF-')
        if (-not $isPdf) { $absent += $pdf }
    }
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

        $note = Get-OpenNote $demo
        if (-not $note) {
            Report 'external: a change by another program is loaded' $false 'no open note in settings.json'
            return
        }

        $rel = [IO.Path]::GetRelativePath((Join-Path $demo 'notes'), $note)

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

# ---------------------------------------------------------------------------------------------------------------
# editor (M4-12, ADR 0023): the editor draws its text itself; UI Automation is how a screen reader – and this
# test – reads it. The client here is the managed one (System.Windows.Automation), which PowerShell on Windows has.
# ---------------------------------------------------------------------------------------------------------------
$script:uiaError = $null
$script:uiaListener = $false

function Initialize-Uia {
    if ('System.Windows.Automation.AutomationElement' -as [type]) { return $true }
    try {
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
    }
    catch {
        $script:uiaError = $_.Exception.Message
        return $false
    }

    # Events arrive on a thread without a runspace, so the handler cannot be a script block.
    try {
        $refs = @(
            [System.Windows.Automation.AutomationElement].Assembly.Location,
            [System.Windows.Automation.AutomationEventArgs].Assembly.Location,
            [System.Windows.Rect].Assembly.Location) | Select-Object -Unique
        Add-Type -ReferencedAssemblies $refs -TypeDefinition @'
using System.Windows.Automation;

public static class WolfMarkSmokeUia
{
    private static int _events;
    private static AutomationEventHandler _handler;

    public static int Events { get { return _events; } }

    public static void Listen(AutomationElement element)
    {
        // A plain count: only "did any arrive" matters (and with -ReferencedAssemblies Interlocked is not in reach).
        _handler = (sender, args) => { _events++; };
        Automation.AddAutomationEventHandler(TextPattern.TextChangedEvent, element, TreeScope.Element, _handler);
        Automation.AddAutomationEventHandler(TextPattern.TextSelectionChangedEvent, element, TreeScope.Element, _handler);
    }

    public static void Stop()
    {
        Automation.RemoveAllEventHandlers();
        _events = 0;
    }
}
'@
        $script:uiaListener = $true
    }
    catch {
        $script:uiaError = "no event listener: $($_.Exception.Message)"
    }

    return $true
}

function Get-UiaEditor([System.Diagnostics.Process] $process, [string] $id, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    while ((Get-Date) -lt $deadline -and -not $process.HasExited) {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            $found = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
            if ($found) { return $found }
        }
        Start-Sleep -Milliseconds 300
    }
    return $null
}

# The note the demo starts on (settings.json, written before the window shows).
function Get-OpenNote([string] $demoDir) {
    $settings = Get-Content (Join-Path $demoDir 'local\settings.json') -Raw
    if ($settings -notmatch '"lastNotePath":\s*"([^"]+)"') { return $null }
    $note = Join-Path (Join-Path $demoDir 'notes') $Matches[1].Replace('/', '\')
    if (Test-Path $note) { $note } else { $null }
}

function Test-Editor {
    $demo = Join-Path $WorkDir 'demo-editor'
    $main = $null
    try {
        if (-not (Initialize-Uia)) {
            Report 'editor: found by UI Automation' $false "this PowerShell has no UI Automation client: $script:uiaError"
            return
        }

        $main = Start-WolfMark @('--demo', $demo)
        if (-not ((Wait-Window $main 90) -and (Wait-Log $demo 'Ready to type' 90))) {
            Report 'editor: found by UI Automation' $false "not ready within 90 s (exited: $($main.HasExited))`n$(Get-Problems (Get-Log $demo))"
            return
        }

        $note = Get-OpenNote $demo
        if (-not $note) {
            Report 'editor: found by UI Automation' $false 'no open note in settings.json'
            return
        }

        Start-Sleep -Seconds 2 # the first index scan and the watcher are up after the window
        $text = "# Smoke`n`nfirst line of text`nsecond line, **bold** and a [link](https://example.com)`n"
        Set-Content $note $text -Encoding utf8 -NoNewline
        if (-not (Wait-Reloads $demo 1 20)) {
            Report 'editor: found by UI Automation' $false 'the note written for the test was not loaded'
            return
        }

        $editor = Get-UiaEditor $main 'NoteEditor' 20
        if (-not $editor) {
            Report 'editor: found by UI Automation' $false "no element with the automation id NoteEditor in the main window"
            return
        }

        $type = $editor.Current.ControlType.ProgrammaticName
        Report 'editor: found by UI Automation' ($type -eq 'ControlType.Edit' -and $editor.Current.Name) `
            "$type, name '$($editor.Current.Name)', class $($editor.Current.ClassName), keyboard focus: $($editor.Current.HasKeyboardFocus)"

        $tp = $null; $vp = $null
        $hasText = $editor.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref] $tp)
        $hasValue = $editor.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref] $vp)
        Report 'editor: offers the Text and Value patterns' ($hasText -and $hasValue) "text: $hasText, value: $hasValue"
        if (-not ($hasText -and $hasValue)) { return }

        $read = $tp.DocumentRange.GetText(-1)
        Report 'editor: the text read is the text of the file' (($read -ceq $text) -and ($vp.Current.Value -ceq $text)) `
            "read: $($read.Replace("`n", '~'))"

        # By lines, as a screen reader reads: the heading, then two lines on.
        $line = [System.Windows.Automation.Text.TextUnit]::Line
        $range = $tp.DocumentRange.Clone()
        $range.ExpandToEnclosingUnit($line)
        $first = $range.GetText(-1)
        $moved = $range.Move($line, 2)
        $third = $range.GetText(-1)
        Report 'editor: moving by lines' (($first -ceq "# Smoke`n") -and ($moved -eq 2) -and ($third -ceq "first line of text`n")) `
            "first: '$($first.Replace("`n", '~'))', moved: $moved, then: '$($third.Replace("`n", '~'))'"

        $range.Select()
        Start-Sleep -Milliseconds 300
        $selected = $tp.GetSelection()[0].GetText(-1)
        Report 'editor: a range selected by the client is the selection' ($selected -ceq $third) "selection: '$($selected.Replace("`n", '~'))'"

        # Rectangles must be on screen where the editor is – this is what a magnifier and a caret tracker follow.
        $box = $editor.Current.BoundingRectangle
        $rects = @($range.GetBoundingRectangles())
        $inside = $rects.Count -gt 0
        foreach ($r in $rects) {
            if ($r.Width -le 0 -or $r.Height -le 0 -or $r.Left -lt $box.Left - 2 -or $r.Top -lt $box.Top - 2 -or $r.Right -gt $box.Right + 2 -or $r.Bottom -gt $box.Bottom + 2) { $inside = $false }
        }
        Report 'editor: rectangles of the text are inside the editor' $inside `
            "editor: $([int]$box.Left),$([int]$box.Top) $([int]$box.Width)x$([int]$box.Height); text: $(($rects | ForEach-Object { "$([int]$_.Left),$([int]$_.Top) $([int]$_.Width)x$([int]$_.Height)" }) -join ' | ')"

        # "Typing": the client sets the text; the app must treat it as the user's – autosave writes it.
        if ($vp.Current.IsReadOnly) {
            Report 'editor: text set by a client is saved like typed text' $false 'the open note is read-only'
        }
        else {
            if ($script:uiaListener) { [WolfMarkSmokeUia]::Listen($editor) }
            $typed = "# Typed by the smoke test`n`n- [ ] through UI Automation`n"
            $vp.SetValue($typed)
            $deadline = (Get-Date).AddSeconds(15)
            $onDisk = ''
            while ((Get-Date) -lt $deadline) {
                $onDisk = (Get-Content $note -Raw).Replace("`r`n", "`n")
                if ($onDisk.TrimEnd("`n") -ceq $typed.TrimEnd("`n")) { break }
                Start-Sleep -Milliseconds 300
            }
            $after = $tp.DocumentRange.GetText(-1)
            Report 'editor: text set by a client is saved like typed text' (($onDisk.TrimEnd("`n") -ceq $typed.TrimEnd("`n")) -and ($after -ceq $typed)) `
                "file: $($onDisk.Replace("`n", '~')); editor: $($after.Replace("`n", '~'))"
            if ($script:uiaListener) {
                Start-Sleep -Milliseconds 500
                $events = [WolfMarkSmokeUia]::Events
                [WolfMarkSmokeUia]::Stop()
                Report 'editor: a listening client hears about the change' ($events -gt 0) "events: $events"
            }
        }

        $problems = Get-Problems (Get-Log $demo)
        Report 'editor: no errors logged' (-not $problems -and -not $main.HasExited) $(if ($problems) { $problems } else { "clean log, app running: $(-not $main.HasExited)" })
    }
    finally {
        Stop-WolfMark @($main)
    }
}

# ---------------------------------------------------------------------------------------------------------------
# editorperf (M4-12): does UI Automation cost the one who does not use it, and what does it cost with a client?
# The app measures itself (--trace-editor: key down to the frame that shows it); here the same keys are pressed
# twice – once with no client at all, once with one that listens to the editor's events and, like a screen reader,
# asks for the text and the rectangle at the caret after every key.
# ---------------------------------------------------------------------------------------------------------------
if (-not ('WolfMarkSmokeInput' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class WolfMarkSmokeInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    // Windows lets only the foreground program hand the foreground over (a later launch of the script's is not
    // it any more): for the call this thread shares the input state of the window that is in front.
    public static bool Foreground(IntPtr hwnd)
    {
        for (var attempt = 0; attempt < 3 && GetForegroundWindow() != hwnd; attempt++)
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, 9); // SW_RESTORE
            }

            var front = GetForegroundWindow();
            var frontThread = front == IntPtr.Zero ? 0 : GetWindowThreadProcessId(front, IntPtr.Zero);
            var self = GetCurrentThreadId();
            var attached = frontThread != 0 && frontThread != self && AttachThreadInput(self, frontThread, true);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            if (attached)
            {
                AttachThreadInput(self, frontThread, false);
            }

            System.Threading.Thread.Sleep(300);
        }

        return GetForegroundWindow() == hwnd;
    }

    // One key press – only while the app's window is in front: the keys must never land in another program.
    public static bool Key(IntPtr hwnd, ushort virtualKey)
    {
        if (GetForegroundWindow() != hwnd)
        {
            return false;
        }

        var scan = (ushort)MapVirtualKey(virtualKey, 0);
        var inputs = new INPUT[2];
        inputs[0].type = 1;
        inputs[0].u.ki.wVk = virtualKey;
        inputs[0].u.ki.wScan = scan;
        inputs[1].type = 1;
        inputs[1].u.ki.wVk = virtualKey;
        inputs[1].u.ki.wScan = scan;
        inputs[1].u.ki.dwFlags = 2; // KEYEVENTF_KEYUP
        return SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT))) == 2;
    }
}
'@
}

# Rows of logs\editor-trace.txt by phase: n, mean, p50, p95, p99, max (ms).
function Get-TracePhases([string] $demoDir) {
    $phases = @{}
    $file = Join-Path $demoDir 'local\logs\editor-trace.txt'
    if (Test-Path $file) {
        foreach ($row in Get-Content $file) {
            if ($row -match '^(\w+)\s+(\d+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*$') {
                $phases[$Matches[1]] = [pscustomobject]@{
                    N = [int]$Matches[2]; Mean = [double]$Matches[3]; P50 = [double]$Matches[4]; P95 = [double]$Matches[5]; Max = [double]$Matches[7]
                }
            }
        }
    }
    return $phases
}

function Format-Phase($phase) {
    if ($phase) { "p50 $($phase.P50) / p95 $($phase.P95) / max $($phase.Max) ms (n $($phase.N))" } else { 'none recorded' }
}

# Types into a 5 000-line note and returns the app's own trace; a string when it could not be done.
function Measure-Typing([string] $name, [bool] $withClient) {
    $demo = Join-Path $WorkDir $name
    $main = $null
    try {
        $main = Start-WolfMark @('--demo', $demo, '--trace-editor')
        if (-not ((Wait-Window $main 90) -and (Wait-Log $demo 'Ready to type' 90))) { return "not ready within 90 s (exited: $($main.HasExited))" }
        $note = Get-OpenNote $demo
        if (-not $note) { return 'no open note in settings.json' }

        Start-Sleep -Seconds 2
        $lines = foreach ($i in 0..4999) {
            if ($i % 25 -eq 0) { "## Section $i" } else { "- [ ] task $i with **bold**, *italic*, ``code``, [link](https://example.com) and #tag" }
        }
        Set-Content $note ($lines -join "`n") -Encoding utf8 -NoNewline
        if (-not (Wait-Reloads $demo 1 30)) { return 'the long note was not loaded' }
        Start-Sleep -Seconds 3 # line heights are measured in the background after the load

        $main.Refresh()
        $window = $main.MainWindowHandle
        if (-not [WolfMarkSmokeInput]::Foreground($window)) { return 'skipped: the window could not be brought to the front, so no keys were sent' }

        $tp = $null
        if ($withClient) {
            if (-not (Initialize-Uia)) { return "no UI Automation client: $script:uiaError" }
            $editor = Get-UiaEditor $main 'NoteEditor' 20
            if (-not $editor) { return 'no element with the automation id NoteEditor' }
            if (-not $editor.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref] $tp)) { return 'the editor has no Text pattern' }
            if ($script:uiaListener) { [WolfMarkSmokeUia]::Listen($editor) }
        }

        $character = if ($withClient) { [System.Windows.Automation.Text.TextUnit]::Character } else { $null }
        $sent = 0
        foreach ($i in 1..200) {
            $key = if ($i % 40 -eq 0) { 0x0D } else { 0x41 + ($i % 26) } # Enter now and then, letters otherwise
            if (-not [WolfMarkSmokeInput]::Key($window, [uint16]$key)) { break }
            $sent++
            Start-Sleep -Milliseconds 40
            if ($withClient) {
                # What a screen reader does after a key: where is the caret, what is there, where on screen.
                $caret = $tp.GetSelection()[0]
                $caret.ExpandToEnclosingUnit($character)
                $null = $caret.GetText(64)
                $null = $caret.GetBoundingRectangles()
            }
        }

        $events = if ($withClient -and $script:uiaListener) { [WolfMarkSmokeUia]::Events } else { 0 }
        if ($withClient -and $script:uiaListener) { [WolfMarkSmokeUia]::Stop() }
        if ($sent -lt 200) { return "skipped: the window lost the foreground after $sent keys" }

        Start-Sleep -Seconds 7 # the trace is written every 5 s
        $phases = Get-TracePhases $demo
        if (-not $phases['KeyToFrame']) { return "no KeyToFrame in editor-trace.txt after $sent keys" }
        return [pscustomobject]@{ Phases = $phases; Events = $events; Problems = (Get-Problems (Get-Log $demo)) }
    }
    finally {
        Stop-WolfMark @($main)
    }
}

function Test-EditorPerf {
    $check = 'editorperf: typing with a UI Automation client'
    $plain = Measure-Typing 'demo-editorperf-plain' $false
    if ($plain -is [string]) {
        Report $check ($plain.StartsWith('skipped')) "without a client: $plain"
        return
    }

    $client = Measure-Typing 'demo-editorperf-client' $true
    if ($client -is [string]) {
        Report $check ($client.StartsWith('skipped')) "with a client: $client"
        return
    }

    $a = $plain.Phases['KeyToFrame']; $b = $client.Phases['KeyToFrame']
    $delta = [math]::Round($b.P50 - $a.P50, 2)
    $detail = @(
        "key to frame without a client: $(Format-Phase $a)"
        "key to frame with a client:    $(Format-Phase $b) – median $(if ($delta -le 0) { $delta } else { "+$delta" }) ms, budget $AutomationBudgetMs ms"
        "edit (model, layout): $(Format-Phase $plain.Phases['Edit']) without, $(Format-Phase $client.Phases['Edit']) with"
        "events raised for the client: $(Format-Phase $client.Phases['AutomationEvent']); received: $($client.Events)$(if (-not $script:uiaListener) { " ($script:uiaError)" })"
        "client's questions answered on the UI thread: $(Format-Phase $client.Phases['AutomationQuery'])"
        "without a client the editor raised and answered: $(Format-Phase $plain.Phases['AutomationEvent']) / $(Format-Phase $plain.Phases['AutomationQuery'])"
    ) -join "`n"
    Report $check ($delta -le $AutomationBudgetMs) $detail
    $problems = @($plain.Problems, $client.Problems | Where-Object { $_ }) -join "`n"
    Report 'editorperf: no errors logged' (-not $problems) $(if ($problems) { $problems } else { 'clean log' })
}

function Get-ReadyTimes([string] $demoDir) {
    [regex]::Matches((Get-Log $demoDir), 'Ready to type (\d+) ms after the process started \(first frame (\d+) ms\)') |
        ForEach-Object { [pscustomobject]@{ Ready = [int]$_.Groups[1].Value; FirstFrame = [int]$_.Groups[2].Value } }
}

function Test-Startup {
    $demo = Join-Path $WorkDir 'demo-startup'
    $times = [System.Collections.Generic.List[object]]::new()
    $withExperiment = [System.Collections.Generic.List[object]]::new()
    $runs = if ($StartupExperiment) { 2 * $StartupRuns } else { $StartupRuns }
    # Start 0 creates the demo notes and the index – not measured; then starts on existing data
    # (with -StartupExperiment every second one with the experiment on).
    for ($run = 0; $run -le $runs; $run++) {
        $before = @(Get-ReadyTimes $demo).Count
        $marksBefore = [regex]::Matches((Get-Log $demo), 'Startup marks').Count
        $experiment = $StartupExperiment -and $run -gt 0 -and $run % 2 -eq 0
        $env:WOLFMARK_EXPERIMENT = if ($experiment) { $StartupExperiment } else { $null }
        $p = Start-WolfMark @('--demo', $demo)
        $env:WOLFMARK_EXPERIMENT = $null
        try {
            $deadline = (Get-Date).AddSeconds(90)
            while (@(Get-ReadyTimes $demo).Count -le $before -and -not $p.HasExited -and (Get-Date) -lt $deadline) {
                Start-Sleep -Milliseconds 100
            }

            # The step-by-step marks are logged a moment after "Ready to type" (when the panels are loaded): wait for
            # them, or the log of a start killed at once cannot tell where its time went.
            $deadline = (Get-Date).AddSeconds(3)
            while ([regex]::Matches((Get-Log $demo), 'Startup marks').Count -le $marksBefore -and -not $p.HasExited -and (Get-Date) -lt $deadline) {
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

    $median = ($times | Sort-Object Ready)[[math]::Floor(($times.Count - 1) / 2)]
    $list = ($times | ForEach-Object { "$($_.Ready) ms (first frame $($_.FirstFrame) ms)" }) -join ', '
    # Where the time goes (logged since 2026-11-16): Main, OnLaunched, data and index open, window built, activated, first frame.
    $phases = @([regex]::Matches((Get-Log $demo), 'Startup \(ms since the process started\): ([^\r\n]+)') | Select-Object -Last ([math]::Min(3, $StartupRuns)) |
        ForEach-Object { $_.Groups[1].Value })
    Report 'startup: ready to type' ($median.Ready -le $StartupBudgetMs) "median $($median.Ready) ms, budget $StartupBudgetMs ms – $list$(if ($phases -and -not $StartupExperiment) { "`n" + ($phases -join "`n") })"
    if ($StartupExperiment) {
        $exMedian = ($withExperiment | Sort-Object Ready)[[math]::Floor(($withExperiment.Count - 1) / 2)]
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
if ($Checks -contains 'editor') { Test-Editor }
if ($Checks -contains 'editorperf') { Test-EditorPerf }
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
