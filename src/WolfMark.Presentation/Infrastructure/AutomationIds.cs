namespace WolfMark.App.Infrastructure;

/// <summary>
/// Ids UI Automation clients find the editors by (M4-12, ADR 0023) – the smoke tests and anything else that drives
/// the app from outside. The same on Windows and on the desktop port, in every language; changing one breaks tests.
/// </summary>
internal static class AutomationIds
{
    public const string NoteEditor = "NoteEditor";
    public const string QuickNoteEditor = "QuickNoteEditor";
    public const string ExternalNoteEditor = "ExternalNoteEditor";
    public const string DayPageEditor = "DayPageEditor";
}
