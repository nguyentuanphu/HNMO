// <copyright file="AccountState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The states of an account.
/// </summary>
public enum AccountState
{
    /// <summary>A normal account.</summary>
    Normal = 0,

    /// <summary>A spectator.</summary>
    Spectator = 1,

    /// <summary>A game master.</summary>
    GameMaster = 2,

    /// <summary>An invisible game master.</summary>
    GameMasterInvisible = 3,

    /// <summary>A banned account.</summary>
    Banned = 4,

    /// <summary>A temporarily banned account.</summary>
    TemporarilyBanned = 5,
}
