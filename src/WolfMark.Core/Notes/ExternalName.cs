using System.Buffers;
using System.Globalization;
using System.Text;

namespace WolfMark.Core.Notes;

/// <summary>
/// The name a copy of a file from outside the notes gets among them (ADR 0021): the file's own name, cleaned. The
/// name comes from another program or from whoever sent the file, so nothing in it is trusted – it must not leave
/// the day's folder, hide what it is, be a name Windows or OneDrive refuse, or read as a note's own name (a file
/// called <c>2024.md</c> would become a note written at 20:24). The Android app's <c>ExternalName</c> is the same
/// rule; both are checked against <c>testdata/external-names.json</c>.
/// </summary>
public static class ExternalName
{
    /// <summary>The longest name kept, in characters (code points), without the extension.</summary>
    public const int MaxStem = 100;

    private const string Forbidden = "\\/:*?\"<>|";
    private static readonly string[] Extensions = [".markdown", ".md"];
    private static readonly char[] Ends = [' ', '.'];
    private static readonly char[] Starts = [' ', '.', '~'];

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// The file name of the copy, ending in <c>.md</c>; null when nothing usable is left – the copy is then named
    /// by the time, like any new note.
    /// </summary>
    public static string? Clean(string? displayName)
    {
        if (displayName is null)
        {
            return null;
        }

        // Only the last segment: no folders, no way up.
        var last = displayName.AsSpan(displayName.AsSpan().LastIndexOfAny('/', '\\') + 1);

        var kept = new StringBuilder(last.Length);
        Span<char> utf16 = stackalloc char[2];
        while (!last.IsEmpty)
        {
            var status = Rune.DecodeFromUtf16(last, out var rune, out var consumed);
            last = last[consumed..];
            if (status != OperationStatus.Done)
            {
                continue; // half of a character
            }

            if (rune.Value is >= 0x09 and <= 0x0D)
            {
                // Tab and line ends separate words; every other control character just goes.
                AppendSpace(kept);
                continue;
            }

            switch (Rune.GetUnicodeCategory(rune))
            {
                case UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator:
                    AppendSpace(kept);
                    break;
                // Invisible characters, among them the ones that turn the direction of the text around.
                case UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate:
                    break;
                default:
                    if (rune.Value > 0x7F || !Forbidden.Contains((char)rune.Value))
                    {
                        kept.Append(utf16[..rune.EncodeToUtf16(utf16)]);
                    }

                    break;
            }
        }

        var stem = kept.ToString().Normalize(NormalizationForm.FormC);

        // The extension first: ".md" is a file without a name, not a file called "md".
        while (true)
        {
            stem = stem.TrimEnd(Ends);
            var extension = Array.Find(Extensions, e => stem.EndsWith(e, StringComparison.OrdinalIgnoreCase));
            if (extension is null)
            {
                break;
            }

            stem = stem[..^extension.Length];
        }

        stem = Cut(stem.TrimStart(Starts)).TrimEnd(Ends);

        if (stem.Length == 0 || stem.StartsWith("_vti_", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var dot = stem.IndexOf('.');
        if (Reserved.Contains((dot < 0 ? stem : stem[..dot]).TrimEnd(' ')))
        {
            return null;
        }

        var name = stem + NoteName.Extension;

        // A name of the notes' own grammar would give the copy a time, and maybe a tag, it never had.
        return NoteName.TryParse(name, out _) ? null : name;
    }

    /// <summary>At most <see cref="MaxStem"/> characters, never half of one.</summary>
    private static string Cut(string stem)
    {
        var count = 0;
        for (var i = 0; i < stem.Length; i += char.IsSurrogatePair(stem, i) ? 2 : 1)
        {
            if (count++ == MaxStem)
            {
                return stem[..i];
            }
        }

        return stem;
    }

    private static void AppendSpace(StringBuilder to)
    {
        if (to.Length > 0 && to[^1] != ' ')
        {
            to.Append(' ');
        }
    }
}
