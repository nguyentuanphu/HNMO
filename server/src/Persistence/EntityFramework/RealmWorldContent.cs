// <copyright file="RealmWorldContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>What <see cref="RealmWorldProbe"/> found in an existing database.</summary>
/// <param name="IsMarked">Whether the database has the mark <see cref="RealmWorldProbe.BuildingMark"/>.</param>
/// <param name="HasTables">Whether there is any table.</param>
/// <param name="HasMigrationHistory">Whether the table of the applied migrations exists.</param>
/// <param name="HasConfiguration">Whether the game configuration has a row; the first step of building a world writes it.</param>
/// <param name="HasPlugIns">Whether a plugin configuration has a row; only the last step of building a world writes them, in one transaction.</param>
/// <param name="HasPlayers">Whether there is an account, a character or a guild.</param>
public readonly record struct RealmWorldContent(
    bool IsMarked,
    bool HasTables,
    bool HasMigrationHistory,
    bool HasConfiguration,
    bool HasPlugIns,
    bool HasPlayers);
