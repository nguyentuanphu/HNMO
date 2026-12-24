// <copyright file="PetExperiencePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Pet;

/// <summary>Gives the horse and the raven of a player a share of the experience for a kill.</summary>
[Guid("6B9A0A0E-5C6A-4E8F-A4E1-3C7B8B9A2D51")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PetExperiencePlugIn_Name), Description = nameof(PlugInResources.PetExperiencePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class PetExperiencePlugIn : IPlayerGainedExperiencePlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerGainedExperienceAsync(Player player, int experience, IAttackable? killedObject)
    {
        List<Item> raised = [];
        return player.ChangeStoredDataAsync(
            () =>
            {
                List<Item> pets = [.. new[] { player.Inventory?.GetItem(InventoryConstants.PetSlot), player.Inventory?.GetItem(InventoryConstants.RightHandSlot) }.OfType<Item>().Where(CanLearn)];
                if (PetLevels.GetShare(experience, pets.Count) is not (> 0 and var share))
                {
                    return;
                }

                foreach (var pet in pets)
                {
                    // Unconfirmed: a raven which waits for the leadership of its owner keeps its experience at the maximum.
                    pet.PetExperience = (int)Math.Min((long)pet.PetExperience + share, int.MaxValue);
                    for (var i = PetLevels.CountGainedLevels(pet, player.Attributes?[Stats.TotalLeadership] ?? 0); i > 0; i--)
                    {
                        pet.Level++;
                        raised.Add(pet);
                    }
                }
            },
            async () =>
            {
                foreach (var pet in raised.Distinct())
                {
                    player.RefreshPowerUps(pet);
                }

                foreach (var pet in raised)
                {
                    await player.InvokeViewPlugInAsync<IPetInfoViewPlugIn>(x => x.ShowPetInfoAsync(pet, pet.ItemSlot, PetStorageLocation.InventoryPetSlot)).ConfigureAwait(false);
                }
            });
    }

    private static bool CanLearn(Item item)
        => item is { Durability: > 0, Definition: { MaximumItemLevel: > 0 } definition } && definition.IsTrainablePet() && item.Level < definition.MaximumItemLevel;
}
