// <copyright file="IItemRegistrationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

/// <summary>
/// Shows the registration of items at an NPC.
/// </summary>
public interface IItemRegistrationResultPlugIn : IViewPlugIn
{
    /// <summary>Shows what has happened.</summary>
    /// <param name="npcNumber">The number of the NPC.</param>
    /// <param name="operation">What has happened.</param>
    /// <returns>The task.</returns>
    ValueTask RegistrationResultAsync(short npcNumber, ItemRegistrationOperation operation);
}
