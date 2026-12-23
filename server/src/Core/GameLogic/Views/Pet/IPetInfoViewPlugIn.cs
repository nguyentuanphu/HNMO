// <copyright file="IPetInfoViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Pet;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>
/// Shows how far a pet is.
/// </summary>
public interface IPetInfoViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the level, the experience and the health of a pet.</summary>
    /// <param name="petItem">The pet.</param>
    /// <param name="slot">Its slot.</param>
    /// <param name="petStorageLocation">Where it is.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPetInfoAsync(Item petItem, byte slot, PetStorageLocation petStorageLocation);
}
