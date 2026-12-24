// <copyright file="BackupEntryException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// Thrown when an entry of a backup can't be read.
/// </summary>
public sealed class BackupEntryException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BackupEntryException"/> class.
    /// </summary>
    /// <param name="entryName">The name of the broken entry.</param>
    /// <param name="innerException">The reason, which names the broken field if it's known.</param>
    public BackupEntryException(string entryName, Exception innerException)
        : base($"The backup entry '{entryName}' is broken: {innerException.Message}", innerException)
    {
        this.EntryName = entryName;
    }

    /// <summary>
    /// Gets the name of the broken entry.
    /// </summary>
    public string EntryName { get; }
}
