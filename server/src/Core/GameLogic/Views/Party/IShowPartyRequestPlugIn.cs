// <copyright file="IShowPartyRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Party;

/// <summary>Asks the player whether to join a party.</summary>
public interface IShowPartyRequestPlugIn : IViewPlugIn
{
    /// <summary>Shows who asks.</summary>
    /// <param name="requester">The one who asks.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPartyRequestAsync(IPartyMember requester);
}
