// <copyright file="RealmWorldState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>What the own database of a season holds, as far as its next start needs it.</summary>
public enum RealmWorldState
{
    /// <summary>There is no such database.</summary>
    Missing,

    /// <summary>The database has no tables.</summary>
    Empty,

    /// <summary>The database has the tables of the game server, but no world and no players.</summary>
    NotBuilt,

    /// <summary>The database is marked as being built, the world isn't finished, and there are no players.</summary>
    Interrupted,

    /// <summary>The database holds a world.</summary>
    Finished,

    /// <summary>The database has players without a finished world, or tables which aren't the game server's. Nothing may change it on its own.</summary>
    Unclear,
}
