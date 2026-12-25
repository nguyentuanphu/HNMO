// <copyright file="BackupLimitException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// Thrown when a backup file exceeds one of the <see cref="BackupLimits"/>.
/// </summary>
public sealed class BackupLimitException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BackupLimitException"/> class.
    /// </summary>
    /// <param name="kind">The exceeded limit.</param>
    /// <param name="limit">The value of the limit, in bytes or entries.</param>
    /// <param name="entryName">The name of the entry which exceeds the limit, if it's a single one.</param>
    public BackupLimitException(BackupLimitKind kind, long limit, string? entryName = null)
        : base($"The backup exceeds the limit {kind} of {limit}{(entryName is null ? string.Empty : $" with the entry '{entryName}'")}.")
    {
        this.Kind = kind;
        this.Limit = limit;
        this.EntryName = entryName;
    }

    /// <summary>
    /// Gets the exceeded limit.
    /// </summary>
    public BackupLimitKind Kind { get; }

    /// <summary>
    /// Gets the value of the limit, in bytes or entries.
    /// </summary>
    public long Limit { get; }

    /// <summary>
    /// Gets the name of the entry which exceeds the limit, if it's a single one.
    /// </summary>
    public string? EntryName { get; }
}
