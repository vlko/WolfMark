namespace WolfMark.Storage.Settings;

/// <summary>Default notes root (SPEC §3.1): OneDrive → OneDriveConsumer → OneDriveCommercial → Documents.</summary>
public static class RootDirectoryResolver
{
    public const string FolderName = "WolfMark";

    private static readonly string[] OneDriveVariables = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];

    private static readonly (string Variable, OneDriveAccount Account)[] OneDriveAccounts =
    [
        ("OneDriveCommercial", OneDriveAccount.Business),
        ("OneDriveConsumer", OneDriveAccount.Personal),
        ("OneDrive", OneDriveAccount.Personal),
    ];

    public static string ResolveDefault() =>
        ResolveDefault(
            Environment.GetEnvironmentVariable,
            Directory.Exists,
            // Create: a missing ~/Documents would otherwise resolve to "" – notes in the current directory.
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.Create));

    public static string ResolveDefault(Func<string, string?> getEnvironmentVariable, Func<string, bool> directoryExists, string documentsFolder)
    {
        foreach (var variable in OneDriveVariables)
        {
            var value = getEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(value) && directoryExists(value))
            {
                return Path.Combine(value, FolderName);
            }
        }

        return Path.Combine(documentsFolder, FolderName);
    }

    /// <summary>The OneDrive folder that holds <paramref name="path"/>; null when the notes are not in OneDrive.</summary>
    public static OneDriveLocation? FindOneDrive(string path) => FindOneDrive(
        path,
        Environment.GetEnvironmentVariable,
        OperatingSystem.IsMacOS() ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : null);

    /// <param name="macHome">
    /// The home folder on macOS, where OneDrive syncs into <c>~/Library/CloudStorage/OneDrive-…</c>; null elsewhere.
    /// Windows names its folders in the environment. Linux has no OneDrive client of Microsoft's.
    /// </param>
    public static OneDriveLocation? FindOneDrive(string path, Func<string, string?> getEnvironmentVariable, string? macHome)
    {
        var full = Path.GetFullPath(path);
        // The work folder first: "OneDrive" alone points at either of the two.
        foreach (var (variable, account) in OneDriveAccounts)
        {
            var value = getEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(value) && IsUnder(full, Path.GetFullPath(value)))
            {
                return new OneDriveLocation(Path.GetFullPath(value), account);
            }
        }

        if (!string.IsNullOrEmpty(macHome))
        {
            var cloud = Path.Combine(Path.GetFullPath(macHome), "Library", "CloudStorage");
            if (IsUnder(full, cloud) && full.Length > cloud.Length + 1)
            {
                var rest = full[(cloud.Length + 1)..];
                var end = rest.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
                var folder = end < 0 ? rest : rest[..end];
                if (folder.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase))
                {
                    var personal = folder.Equals("OneDrive", StringComparison.OrdinalIgnoreCase)
                        || folder.Equals("OneDrive-Personal", StringComparison.OrdinalIgnoreCase);
                    return new OneDriveLocation(Path.Combine(cloud, folder), personal ? OneDriveAccount.Personal : OneDriveAccount.Business);
                }
            }
        }

        return null;
    }

    /// <summary>The folder itself or anything inside it – "OneDriveOld" is not inside "OneDrive".</summary>
    private static bool IsUnder(string fullPath, string fullFolder)
    {
        var folder = fullFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return fullPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            && (fullPath.Length == folder.Length || fullPath[folder.Length] == Path.DirectorySeparatorChar || fullPath[folder.Length] == Path.AltDirectorySeparatorChar);
    }
}
