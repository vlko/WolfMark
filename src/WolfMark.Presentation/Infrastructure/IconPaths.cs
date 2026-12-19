namespace WolfMark.App.Infrastructure;

/// <summary>
/// Icons of the app's own, as path data in a 16 × 16 box – only <c>M</c>, <c>L</c>, <c>Q</c> and <c>Z</c> with
/// absolute points, what the Windows app's parser reads (<c>PathIcons</c>); Avalonia parses the same string. One
/// source, so both apps show the same picture.
/// </summary>
internal static class IconPaths
{
    /// <summary>
    /// The day page (M9-02): three dots down a line and the lines of text beside them – a timeline. Not a calendar
    /// (the month's button stands next to it) and not a plain list.
    /// </summary>
    public const string DayPage =
        "M3.00,1.90Q4.60,1.90 4.60,3.50Q4.60,5.10 3.00,5.10Q1.40,5.10 1.40,3.50Q1.40,1.90 3.00,1.90ZM3.00,6.40Q4.60,6.40 4.60,8.00Q4.60,9.60 3.00,9.60Q1.40,9.60 1.40,8.00Q1.40,6.40 3.00,6.40ZM3.00,10.90Q4.60,10.90 4.60,12.50Q4.60,14.10 3.00,14.10Q1.40,14.10 1.40,12.50Q1.40,10.90 3.00,10.90ZM2.55,4.70L3.45,4.70L3.45,6.80L2.55,6.80ZM2.55,9.20L3.45,9.20L3.45,11.30L2.55,11.30ZM6.50,2.80L15.00,2.80L15.00,4.20L6.50,4.20ZM6.50,7.30L12.80,7.30L12.80,8.70L6.50,8.70ZM6.50,11.80L15.00,11.80L15.00,13.20L6.50,13.20Z";

    /// <summary>Export (M9-06): an arrow down into a tray – out of the app, into a file.</summary>
    public const string Export =
        "M7.30,1.50L8.70,1.50L8.70,7.85L7.30,7.85ZM4.20,6.60L8.00,10.80L11.80,6.60L10.70,5.70L8.00,8.70L5.30,5.70ZM2.00,10.50L3.40,10.50L3.40,13.10L12.60,13.10L12.60,10.50L14.00,10.50L14.00,14.50L2.00,14.50Z";
}
