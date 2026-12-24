namespace AudioFileSorter;

/// <summary>
/// Another sort, in this program or another one, is sorting into the same destination (see
/// <see cref="DestinationLock"/>). Nothing was sorted.
/// </summary>
public sealed class SortBusyException() : IOException(
    "Another sort is already running for this destination folder. Wait for it to finish, then sort again.");
