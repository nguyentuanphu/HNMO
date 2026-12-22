// <copyright file="StoreOpeningResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The answer to a player who wants to open a personal store.</summary>
public enum StoreOpeningResult
{
    /// <summary>The store can be opened.</summary>
    Allowed,

    /// <summary>The store can't be opened.</summary>
    Refused,

    /// <summary>The store can't be opened because of the currency of a price. The player gets a message.</summary>
    CurrencyNotAllowed,
}
