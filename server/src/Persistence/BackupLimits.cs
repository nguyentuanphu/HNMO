// <copyright file="BackupLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// The limits for a backup file which is restored, so that a wrong or prepared file can't use up the memory of the server.
/// </summary>
/// <remarks>
/// They are far above what a server creates. A backup is built in one block of memory, which can't be bigger than 2 GB.
/// The biggest entry is the game configuration with some ten megabytes, and there is one small entry per account.
/// </remarks>
public sealed record BackupLimits
{
    /// <summary>
    /// The number of bytes of a megabyte.
    /// </summary>
    public const long Megabyte = 1024 * 1024;

    /// <summary>
    /// Gets the limits which are used normally.
    /// </summary>
    public static BackupLimits Default { get; } = new();

    /// <summary>
    /// Gets the maximum size of the file in bytes.
    /// </summary>
    public long MaximumFileSize { get; init; } = 2000 * Megabyte;

    /// <summary>
    /// Gets the maximum number of entries.
    /// </summary>
    public int MaximumEntryCount { get; init; } = 1_000_000;

    /// <summary>
    /// Gets the maximum unpacked size of one entry in bytes.
    /// </summary>
    public long MaximumEntrySize { get; init; } = 512 * Megabyte;

    /// <summary>
    /// Gets the maximum unpacked size of all entries together in bytes.
    /// </summary>
    public long MaximumTotalSize { get; init; } = 16_000 * Megabyte;
}
