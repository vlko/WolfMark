namespace WolfMark.Index.Queries;

/// <param name="OnlineOnly">Notes whose file is a cloud placeholder: reading it would download it.</param>
/// <param name="LastFullScan">When the whole folder was last compared with the index; null when never.</param>
public sealed record IndexStats(int Notes, int OnlineOnly, int Conflicts, DateTimeOffset? LastFullScan);
