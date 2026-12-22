// <copyright file="IUpdatePartyListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Party;

/// <summary>
/// Shows the members of the party.
/// </summary>
public interface IUpdatePartyListPlugIn : IViewPlugIn
{
    /// <summary>Shows all members.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdatePartyListAsync();
}
