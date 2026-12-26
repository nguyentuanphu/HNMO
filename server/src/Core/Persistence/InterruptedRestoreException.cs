// <copyright file="InterruptedRestoreException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A restore was interrupted, and the old database can't be taken back. Without it, a new and empty database would take its place.</summary>
/// <param name="databaseName">The name of the database.</param>
/// <param name="copyName">The name which the old database has now.</param>
/// <param name="innerException">The reason.</param>
public class InterruptedRestoreException(string databaseName, string copyName, Exception? innerException = null)
    : Exception($"A restore of the database \"{databaseName}\" was interrupted. Its data is in the database \"{copyName}\", which couldn't be taken back.", innerException)
{
    /// <summary>Gets the name of the database.</summary>
    public string DatabaseName { get; } = databaseName;

    /// <summary>Gets the name which the old database has now.</summary>
    public string CopyName { get; } = copyName;
}
