using SkiaSharp;

namespace WolfMark.Desktop.Infrastructure;

/// <summary>
/// A guard for a system whose default font cannot be used. Avalonia takes the text font from the system (Skia asks
/// fontconfig on Linux); where that answer is no font at all – seen under the <c>sk_SK</c> and <c>cs_CZ</c> locales
/// on a machine whose only font fontconfig offers for the language cannot be loaded: an empty family name – the first
/// text laid out throws "Could not create glyphTypeface" and the app does not start. Fonts asked for by name are
/// still found there, so one of them is made the default.
/// </summary>
internal static class DefaultFont
{
    /// <summary>Common text fonts of Linux desktops (and what macOS and Windows always have), in order of preference.</summary>
    private static readonly string[] Candidates =
    [
        "Noto Sans", "DejaVu Sans", "Cantarell", "Ubuntu", "Liberation Sans", "Open Sans", "Roboto", "FreeSans",
        "Helvetica Neue", "Helvetica", "Segoe UI", "Arial",
    ];

    /// <summary>The family to use instead of the system's default, or null when that one works (the usual case).</summary>
    public static string? Replacement()
    {
        try
        {
            var manager = SKFontManager.Default;
            using var system = SKTypeface.Default;
            if (Works(manager, system?.FamilyName))
            {
                return null;
            }

            foreach (var family in Candidates)
            {
                if (Works(manager, family))
                {
                    return family;
                }
            }

            // None of the usual ones: whatever font the system has for a Latin letter.
            using var any = manager.MatchCharacter('a');
            return Works(manager, any?.FamilyName) ? any!.FamilyName : null;
        }
        catch (Exception)
        {
            return null; // the check itself must never keep the app from starting
        }
    }

    private static bool Works(SKFontManager manager, string? family)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            return false;
        }

        using var found = manager.MatchFamily(family, SKFontStyle.Normal);
        // Asked for by name, fontconfig may answer with another font: only the font itself counts.
        return found is not null && string.Equals(found.FamilyName, family, StringComparison.OrdinalIgnoreCase);
    }
}
