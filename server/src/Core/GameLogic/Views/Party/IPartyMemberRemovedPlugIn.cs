// <copyright file="IPartyMemberRemovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Party;

/// <summary>
/// Shows that a member is no longer in the party.
/// </summary>
public interface IPartyMemberRemovedPlugIn : IViewPlugIn
{
    /// <summary>Removes a member from the view.</summary>
    /// <param name="index">The place of the member in the list.</param>
    /// <returns>The task.</returns>
    ValueTask PartyMemberRemovedAsync(byte index);
}
