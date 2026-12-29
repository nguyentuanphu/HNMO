// <copyright file="MuunCommandAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

/// <summary>Identifies the client command action sent in <c>C1 F5:2B</c> (<c>HnmoMuunCommand</c>).</summary>
public enum MuunCommandAction : byte
{
    /// <summary>Requests the current Muun state snapshot.</summary>
    State = 0,

    /// <summary>Equips a Muun item from the given bag slot.</summary>
    Equip = 1,

    /// <summary>Unequips a Muun from the given Muun slot or bag slot.</summary>
    Unequip = 2,

    /// <summary>Evolves the Muun at the given slot.</summary>
    Evolve = 3,

    /// <summary>Converts a Muun in the given bag slot into energy and evolution points.</summary>
    Convert = 4,

    /// <summary>Levels up the Muun at the given slot using stored energy.</summary>
    LevelUp = 5,

    /// <summary>Feeds a duplicate Muun from the given bag slot into the matching equipped Muun.</summary>
    FeedDuplicate = 6,

    /// <summary>Exchanges a Muun in the given bag slot for evolution stones.</summary>
    Exchange = 7,

    /// <summary>Exchanges a Muun in the given bag slot for evolution stones using an optional idempotency intent identifier.</summary>
    ExchangeWithIntent = 8,
}
