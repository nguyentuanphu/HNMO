// <copyright file="PlayerViews.Pets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Pet;

/// <summary>What the client is told about pets and registered items.</summary>
internal sealed partial class PlayerViews : IPetInfoViewPlugIn, IPetBehaviourChangedViewPlugIn, IPetAttackViewPlugIn, IItemRegistrationResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowPetInfoAsync(Item petItem, byte slot, PetStorageLocation petStorageLocation) => this.Write($"pet {slot} +{petItem.Level} {petStorageLocation}");

    /// <inheritdoc />
    public ValueTask PetBehaviourChangedAsync(Item pet, PetBehaviour behaviour, IAttackable? target) => this.Write($"raven {behaviour} {target?.Id.ToString() ?? "-"}");

    /// <inheritdoc />
    public ValueTask ShowPetAttackAnimationAsync(IIdentifiable owner, Item pet, IAttackable target, PetAttackType attackType) => this.Write($"raven of {owner.Id} hits {target.Id} {attackType}");

    /// <inheritdoc />
    public ValueTask RegistrationResultAsync(short npcNumber, ItemRegistrationOperation operation) => this.Write($"{npcNumber} {operation}");
}
