using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.Storage.CloudFilters;
using Windows.Win32.Storage.FileSystem;

namespace WolfMark.Storage;

/// <summary>Whether the cloud has a file as it is on disk (M8-07).</summary>
public enum CloudSyncState
{
    /// <summary>Not known, or nothing to tell: not in OneDrive, not on Windows, the file is gone.</summary>
    Unknown,

    /// <summary>On disk, and the cloud does not have this version yet.</summary>
    Pending,

    /// <summary>The cloud has what is on disk.</summary>
    Synced,
}

/// <summary>Asks the system about one file. Cheap, but file I/O – never call it on the UI thread.</summary>
public interface ICloudSyncProbe
{
    CloudSyncState Get(string fullPath);
}

/// <summary>
/// Reads what Explorer shows as the green tick: the "in sync" state the sync engine (OneDrive) keeps on the file
/// (Cloud Files API). A file OneDrive has not taken over yet is no placeholder at all – that is "pending" too.
/// Processes see placeholders as they are unless Windows disguises them for compatibility; nothing is changed here.
/// </summary>
[SupportedOSPlatform("windows10.0.16299")]
public sealed class WindowsCloudSyncProbe : ICloudSyncProbe
{
    public unsafe CloudSyncState Get(string fullPath)
    {
        WIN32_FIND_DATAW data;
        fixed (char* path = fullPath)
        {
            var handle = PInvoke.FindFirstFile(path, &data);
            if ((nint)handle.Value == -1) // INVALID_HANDLE_VALUE
            {
                return CloudSyncState.Unknown; // gone, or a path this call cannot take
            }

            PInvoke.FindClose(handle);
        }

        // dwReserved0 holds the reparse tag when the file has a reparse point.
        var state = PInvoke.CfGetPlaceholderStateFromAttributeTag(data.dwFileAttributes, data.dwReserved0);
        if (state == CF_PLACEHOLDER_STATE.CF_PLACEHOLDER_STATE_INVALID)
        {
            return CloudSyncState.Unknown;
        }

        return (state & CF_PLACEHOLDER_STATE.CF_PLACEHOLDER_STATE_IN_SYNC) != 0 ? CloudSyncState.Synced : CloudSyncState.Pending;
    }
}
