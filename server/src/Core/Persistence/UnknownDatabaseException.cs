// <copyright file="UnknownDatabaseException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A database has tables, but the migrations of this program didn't make them.</summary>
/// <param name="databaseName">The name of the database.</param>
public class UnknownDatabaseException(string databaseName)
    : Exception($"The database \"{databaseName}\" has tables, but this program didn't create them. Nothing was changed.")
{
    /// <summary>Gets the name of the database.</summary>
    public string DatabaseName => databaseName;
}
