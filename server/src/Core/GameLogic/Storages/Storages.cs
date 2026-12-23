// <copyright file="Storages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The places between which a player moves items.</summary>
/// <remarks>Unconfirmed: the members. The numbers are only used inside of the server.</remarks>
public enum Storages
{
    /// <summary>What the character wears, its bag and the extensions of the bag.</summary>
    Inventory,

    /// <summary>What the character offers for sale.</summary>
    PersonalStore,

    /// <summary>The vault of the account.</summary>
    Vault,

    /// <summary>What is offered in a trade.</summary>
    Trade,

    /// <summary>What was put into the window of an NPC who works on items.</summary>
    ChaosMachine,
}
