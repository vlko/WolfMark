namespace WolfMark.Storage.Settings;

public enum OneDriveAccount
{
    Personal,

    /// <summary>Work or school (OneDrive for Business).</summary>
    Business,
}

/// <summary>The OneDrive folder the notes live in – known from the path alone, without asking OneDrive.</summary>
/// <param name="Root">The synced OneDrive folder, not the notes folder inside it.</param>
public sealed record OneDriveLocation(string Root, OneDriveAccount Account);
