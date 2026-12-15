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
}
