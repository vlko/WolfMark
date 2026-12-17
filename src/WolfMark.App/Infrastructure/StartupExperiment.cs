namespace WolfMark.App.Infrastructure;

/// <summary>
/// A/B switch for startup optimisations (M4-09): <c>WOLFMARK_EXPERIMENT=name[,name]</c>. tools/smoke-windows.ps1
/// <c>-StartupExperiment name</c> alternates starts with and without it, so both see the same machine state.
/// Tried: "win2d-warmup" (Win2D device + DirectWrite on a pool thread from Main) – −35 ms in the editor, +22 ms in
/// the title bar and Activate (contention), net −17 ms = noise; removed 2026-11-16.
/// "editor-defer-layout" (no layout in the editor's constructor) – −30 ms: the first Direct3D initialisation (~100 ms)
/// moves to WinUI's title bar, Win2D's device then costs ~35 ms instead of ~119 ms; made the default 2026-11-16.
/// "no-editor-surface" (M4-12: the canvas keeps the focus, no control around it and no automation peer) – −3 ms
/// over 15 alternating starts each (432 vs 435 ms), no step of the startup marks differs: the surface costs
/// nothing; removed 2026-12-17 (ADR 0023).
/// </summary>
internal static class StartupExperiment
{
    private static readonly string[] s_active =
        (Environment.GetEnvironmentVariable("WOLFMARK_EXPERIMENT") ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool Is(string name) => s_active.Contains(name, StringComparer.OrdinalIgnoreCase);

    public static string Active => s_active.Length == 0 ? "none" : string.Join(",", s_active);
}
