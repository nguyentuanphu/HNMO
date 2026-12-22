// <copyright file="GensLeaveResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Gens;

/// <summary>
/// The results of leaving a gens.
/// </summary>
public enum GensLeaveResult
{
    /// <summary>The player has left.</summary>
    Success,

    /// <summary>The player belongs to none.</summary>
    NotJoined,

    /// <summary>A guild master can't leave.</summary>
    GuildMaster,

    /// <summary>The NPC belongs to the other gens.</summary>
    DifferentGensNpc,
}
