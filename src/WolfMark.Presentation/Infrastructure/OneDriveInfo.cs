using System.Globalization;
using WolfMark.Index.Queries;
using WolfMark.Storage.Settings;

namespace WolfMark.App.Infrastructure;

/// <summary>
/// What Settings → OneDrive tells about notes kept in OneDrive. All of it comes from the path, the file attributes
/// and the index – OneDrive itself is not asked, and nothing here needs a sign-in.
/// </summary>
/// <param name="KeptOnDevice">
/// "Always keep on this device" is set on the notes folder; null where the system does not tell (not Windows).
/// </param>
/// <param name="LastRecentScan">The last check of the folders of the last days (M11-16) in this run.</param>
internal sealed record OneDriveInfo(OneDriveLocation Location, IndexStats Index, bool? KeptOnDevice, DateTimeOffset? LastRecentScan)
{
    /// <summary>The lines of the section, in the language and formats of the UI.</summary>
    public string Describe()
    {
        var lines = new List<string>
        {
            Strings.Format(Location.Account == OneDriveAccount.Business ? R.Settings_OneDriveBusiness : R.Settings_OneDrivePersonal, Location.Root),
            Strings.Format(R.Settings_OneDriveNotes, Index.Notes, Index.OnlineOnly),
        };
        if (Index.Conflicts > 0)
        {
            lines.Add(Strings.Format(R.Settings_OneDriveConflicts, Index.Conflicts));
        }

        if (KeptOnDevice is { } kept)
        {
            lines.Add(Strings.Get(kept ? R.Settings_OneDriveKept : R.Settings_OneDriveOnDemand));
        }

        lines.Add(Strings.Format(R.Settings_OneDriveFullScan, When(Index.LastFullScan)));
        lines.Add(Strings.Format(R.Settings_OneDriveRecentScan, When(LastRecentScan)));
        return string.Join(Environment.NewLine, lines);
    }

    private static string When(DateTimeOffset? at) => at is { } time
        ? time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
        : Strings.Get(R.Settings_OneDriveNever);
}
