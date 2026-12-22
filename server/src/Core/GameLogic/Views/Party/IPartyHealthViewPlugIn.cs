// <copyright file="IPartyHealthViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Party;

/// <summary>
/// Shows the health and mana of the party.
/// </summary>
public interface IPartyHealthViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the current health and mana of all members.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdatePartyHealthAsync();

    /// <summary>Determines whether the shown values are out of date.</summary>
    /// <returns><c>true</c> if it is.</returns>
    bool IsHealthUpdateNeeded();
}
