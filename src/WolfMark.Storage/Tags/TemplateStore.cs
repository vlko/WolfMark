using WolfMark.Core.Notes;
using WolfMark.Core.Tags;
using WolfMark.Storage.Trash;

namespace WolfMark.Storage.Tags;

/// <summary>
/// Templates of notes (M9-05, ADR 0024): <c>&lt;root&gt;/.wolfmark/templates/&lt;tag&gt;/&lt;name&gt;.md</c> – plain
/// files that travel with the notes; the name of a template is the name of its file. Nothing is cached: templates
/// are read when a note is started, off the UI thread. Writes are atomic, a deleted template goes to the notes'
/// trash (ADR 0016).
/// </summary>
public sealed class TemplateStore(string root, IRecycleBin trash)
{
    public const string FolderName = "templates";

    private const string Extension = ".md";

    /// <summary>Where all templates are.</summary>
    public string TemplatesDirectory { get; } = Path.Combine(root, DirectoryEngine.InternalDirectoryName, FolderName);

    /// <summary>
    /// A name a template can have: what <see cref="ExternalName"/> leaves of it (no folders, nothing Windows or
    /// OneDrive refuse); null when nothing usable is left.
    /// </summary>
    public static string? CleanName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : ExternalName.Clean(name.Trim() + Extension) is { } file ? file[..^Extension.Length] : null;

    /// <summary>The names of the tag's templates, in alphabetical order.</summary>
    public Task<IReadOnlyList<string>> ListAsync(string tag, CancellationToken cancellationToken) =>
        Task.Run(() => List(tag), cancellationToken);

    /// <summary>How many templates each tag has (tags without any are not listed).</summary>
    public Task<IReadOnlyDictionary<string, int>> CountsAsync(CancellationToken cancellationToken) => Task.Run<IReadOnlyDictionary<string, int>>(
        () =>
        {
            var counts = new Dictionary<string, int>(TagName.Comparer);
            if (Directory.Exists(TemplatesDirectory))
            {
                foreach (var folder in Directory.EnumerateDirectories(TemplatesDirectory))
                {
                    var tag = Path.GetFileName(folder);
                    var count = Files(folder).Count();
                    if (count > 0)
                    {
                        counts[tag] = counts.GetValueOrDefault(tag) + count;
                    }
                }
            }

            return counts;
        },
        cancellationToken);

    /// <summary>The text of a template (line ends as <c>\n</c>); null when there is no such template.</summary>
    public async Task<string?> ReadAsync(string tag, string name, CancellationToken cancellationToken)
    {
        if (Find(tag, name) is not { } file)
        {
            return null;
        }

        try
        {
            var text = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
            return text.Replace("\r\n", "\n", StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return null; // gone in the meantime, or not downloaded
        }
    }

    /// <summary>Writes a template (new or changed). The name must be a clean one (<see cref="CleanName"/>).</summary>
    public async Task SaveAsync(string tag, string name, string text, CancellationToken cancellationToken)
    {
        RequireClean(name);
        var file = Find(tag, name) ?? Path.Combine(TagDirectory(tag, create: true), name + Extension);
        await AtomicFile.WriteAllTextAsync(file, text, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Renames a template; false when the tag already has one of the new name (or the old one is gone).</summary>
    public Task<bool> RenameAsync(string tag, string name, string newName, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            RequireClean(newName);
            if (Find(tag, name) is not { } file)
            {
                return false;
            }

            var target = Path.Combine(Path.GetDirectoryName(file)!, newName + Extension);
            var sameFile = string.Equals(Path.GetFileName(file), newName + Extension, StringComparison.OrdinalIgnoreCase);
            if (!sameFile && Find(tag, newName) is not null)
            {
                return false;
            }

            if (!string.Equals(file, target, StringComparison.Ordinal))
            {
                File.Move(file, target, overwrite: false);
            }

            return true;
        },
        cancellationToken);

    /// <summary>Moves a template to the trash of the notes.</summary>
    public async Task DeleteAsync(string tag, string name, CancellationToken cancellationToken)
    {
        if (Find(tag, name) is { } file)
        {
            await trash.MoveToRecycleBinAsync(file, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The tag was renamed, merged into another one (<paramref name="newTag"/> exists) or removed (null): its
    /// templates follow. Merged into a tag that has a template of the same name, a template keeps both: it gets the
    /// old tag in its name. The templates of a removed tag go to the trash.
    /// </summary>
    public async Task MoveTagAsync(string oldTag, string? newTag, CancellationToken cancellationToken)
    {
        if (ExistingTagDirectory(oldTag) is not { } source)
        {
            return;
        }

        if (newTag is null)
        {
            await trash.MoveToRecycleBinAsync(source, cancellationToken).ConfigureAwait(false);
            return;
        }

        await Task.Run(
            () =>
            {
                if (ExistingTagDirectory(newTag) is not { } target || string.Equals(target, source, StringComparison.Ordinal))
                {
                    var renamed = Path.Combine(TemplatesDirectory, newTag);
                    if (string.Equals(renamed, source, StringComparison.Ordinal))
                    {
                        return;
                    }

                    if (!string.Equals(renamed, source, StringComparison.OrdinalIgnoreCase))
                    {
                        Directory.Move(source, renamed);
                        return;
                    }

                    // Only the letter case of the tag differs: on a file system that does not tell the two apart
                    // they are one folder, and its new name takes two steps (as a note's, DirectoryEngine).
                    var temp = source + ".rename" + AtomicFile.TempSuffix;
                    Directory.Move(source, temp);
                    try
                    {
                        Directory.Move(temp, renamed);
                    }
                    catch
                    {
                        Directory.Move(temp, source); // never leave the templates where the app does not look
                        throw;
                    }

                    return;
                }

                foreach (var file in Files(source).ToList())
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    var destination = Path.Combine(target, name + Extension);
                    for (var n = 1; File.Exists(destination); n++)
                    {
                        destination = Path.Combine(target, $"{name} ({oldTag}{(n == 1 ? string.Empty : " " + n.ToString(System.Globalization.CultureInfo.InvariantCulture))}){Extension}");
                    }

                    File.Move(file, destination, overwrite: false);
                }

                if (!Directory.EnumerateFileSystemEntries(source).Any())
                {
                    Directory.Delete(source); // empty: nothing is lost
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    private IReadOnlyList<string> List(string tag) =>
        ExistingTagDirectory(tag) is { } folder
            ? [.. Files(folder).Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.OrdinalIgnoreCase)]
            : [];

    /// <summary>The template files of a folder – not temporary files of a write in progress, not hidden ones.</summary>
    private static IEnumerable<string> Files(string folder) =>
        Directory.EnumerateFiles(folder, "*" + Extension)
            .Where(f => Path.GetFileName(f) is { } name && !name.StartsWith('.') && !AtomicFile.IsTempFile(name)
                && name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase));

    private string? Find(string tag, string name) =>
        ExistingTagDirectory(tag) is { } folder
            ? Files(folder).FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase))
            : null;

    /// <summary>
    /// The tag's folder under the name it has on disk. Tags do not tell upper from lower case; a file system may –
    /// and one that does not says "exists" to <c>Sync</c> when the folder is <c>sync</c>: asked that way, a tag
    /// renamed in letter case only looked like two folders to merge, and every template got the old tag in its name.
    /// </summary>
    private string? ExistingTagDirectory(string tag)
    {
        if (!TagName.IsValid(tag) || !Directory.Exists(TemplatesDirectory))
        {
            return null;
        }

        string? other = null;
        foreach (var directory in Directory.EnumerateDirectories(TemplatesDirectory))
        {
            var name = Path.GetFileName(directory);
            if (string.Equals(name, tag, StringComparison.Ordinal))
            {
                return directory;
            }

            if (other is null && TagName.Comparer.Equals(name, tag))
            {
                other = directory;
            }
        }

        return other;
    }

    private string TagDirectory(string tag, bool create)
    {
        if (!TagName.IsValid(tag))
        {
            throw new ArgumentException("Not a tag: " + tag, nameof(tag));
        }

        var folder = ExistingTagDirectory(tag) ?? Path.Combine(TemplatesDirectory, tag);
        if (create)
        {
            Directory.CreateDirectory(folder);
        }

        return folder;
    }

    private static void RequireClean(string name)
    {
        if (CleanName(name) != name)
        {
            throw new ArgumentException("Not a template name: " + name, nameof(name));
        }
    }
}
