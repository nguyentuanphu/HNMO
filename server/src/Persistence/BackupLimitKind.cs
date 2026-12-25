// <copyright file="BackupLimitKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// The limit of <see cref="BackupLimits"/> which a file exceeds.
/// </summary>
public enum BackupLimitKind
{
    /// <summary>
    /// The size of the file itself.
    /// </summary>
    FileSize,

    /// <summary>
    /// The number of entries in the archive.
    /// </summary>
    EntryCount,

    /// <summary>
    /// The unpacked size of one entry.
    /// </summary>
    EntrySize,

    /// <summary>
    /// The unpacked size of all entries together.
    /// </summary>
    TotalSize,
}
