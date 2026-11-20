using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Windows.Win32;
using Windows.Win32.Foundation;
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
/// (Cloud Files API). A file OneDrive has not taken over yet is no cloud file at all – that is "pending" too.
/// The filter is asked through a handle (<c>CfGetPlaceholderInfo</c>): the reparse tag in a directory listing says
/// the same, but Windows hides it from processes it runs with disguised placeholders – then every file looked pending.
/// </summary>
[SupportedOSPlatform("windows10.0.16299")]
public sealed partial class WindowsCloudSyncProbe(ILogger<WindowsCloudSyncProbe> logger) : ICloudSyncProbe
{
    private const int NotACloudFile = unchecked((int)0x80070178); // ERROR_NOT_A_CLOUD_FILE
    private const int MoreData = unchecked((int)0x800700EA);      // ERROR_MORE_DATA: the fixed part is filled in
    private const uint FileReadAttributes = 0x80;

    private int _lastUnexpected;

    public unsafe CloudSyncState Get(string fullPath)
    {
        HANDLE handle;
        fixed (char* path = fullPath)
        {
            // Attributes only: this never downloads an online-only file, and shares everything with OneDrive.
            handle = PInvoke.CreateFile(
                path,
                FileReadAttributes,
                FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
                null,
                FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                0,
                default);
        }

        if ((nint)handle.Value == -1) // INVALID_HANDLE_VALUE: gone, or not to be opened now
        {
            return CloudSyncState.Unknown;
        }

        try
        {
            // The file identity follows the fixed part; OneDrive's is short, and it is not needed anyway.
            const int Size = 1024;
            var buffer = stackalloc byte[Size];
            uint returned;
            var result = PInvoke.CfGetPlaceholderInfo(handle, CF_PLACEHOLDER_INFO_CLASS.CF_PLACEHOLDER_INFO_BASIC, buffer, Size, &returned);
            if (result.Value == NotACloudFile)
            {
                return CloudSyncState.Pending;
            }

            if (result.Value < 0 && result.Value != MoreData)
            {
                if (Interlocked.Exchange(ref _lastUnexpected, result.Value) != result.Value)
                {
                    LogUnexpected(result.Value);
                }

                return CloudSyncState.Unknown;
            }

            var info = (CF_PLACEHOLDER_BASIC_INFO*)buffer;
            return info->InSyncState == CF_IN_SYNC_STATE.CF_IN_SYNC_STATE_IN_SYNC ? CloudSyncState.Synced : CloudSyncState.Pending;
        }
        finally
        {
            PInvoke.CloseHandle(handle);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "OneDrive state of the open note cannot be read (0x{Result:X8})")]
    private partial void LogUnexpected(int result);
}
