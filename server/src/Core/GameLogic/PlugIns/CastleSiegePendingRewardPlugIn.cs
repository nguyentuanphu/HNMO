// <copyright file="CastleSiegePendingRewardPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Gives a player who comes into the world the rewards of the castle siege which couldn't be given before.</summary>
/// <remarks>Missing: the identifier of the original plug-in, so this one is new. It runs in all realms, as before.</remarks>
[Guid("EA4DB403-84F2-4E31-B4D4-441B3EADFCB6")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegePendingRewardPlugIn_Name), Description = nameof(PlugInResources.CastleSiegePendingRewardPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CastleSiegePendingRewardPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    /// <remarks>What doesn't fit into the bag, or is switched off, waits further.</remarks>
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        => previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld
            ? player.RunPersistenceExclusiveAsync(() => GiveAsync(player))
            : default;

    /// <summary>Gives a player the stored rewards for which there is room.</summary>
    /// <param name="player">The player. Its data must be used exclusively.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask GiveAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character || player.SavesDisabled)
        {
            return;
        }

        if (player.HasOfferedItems)
        {
            _ = await player.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false);
            return;
        }

        var game = player.GameContext;
        var logger = game.LoggerFactory.CreateLogger<CastleSiegePendingRewardPlugIn>();
        using var storage = game.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, game.Configuration);
        foreach (var reward in (await storage.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false)).Where(x => x.CharacterId == character.Id).ToList())
        {
            if (player.SavesDisabled)
            {
                break;
            }

            var definition = game.Configuration.Items.FirstOrDefault(x => x.GetId() == reward.ItemDefinitionId);
            var template = new TemporaryItem { Definition = definition };
            if (definition is not null)
            {
                template.Durability = template.IsStackable() ? 1 : Math.Max((byte)1, definition.Durability);
                if (!definition.IsActive)
                {
                    logger.LogWarning(
                        "Castle siege pending reward {RewardId} for character {CharacterId} was skipped because item {ItemId} ({Group}:{Number}) is switched off.",
                        reward.Id,
                        character.Id,
                        reward.ItemDefinitionId,
                        definition.Group,
                        definition.Number);
                    continue;
                }

                if (player.Inventory?.CheckInvSpace(template) is null)
                {
                    continue;
                }
            }

            if (definition is null)
            {
                if (await player.PersistenceContext.GetByIdAsync<CastleSiegePendingReward>(reward.Id).ConfigureAwait(false) is not { } own)
                {
                    continue;
                }

                await player.PersistenceContext.DeleteAsync(own).ConfigureAwait(false);
                var missingSaved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
                if (missingSaved is true)
                {
                    logger.LogWarning("A reward of the castle siege was removed, because there is no item definition {Id}.", reward.ItemDefinitionId);
                }
                else if (missingSaved is false)
                {
                    var restored = player.PersistenceContext.CreateNew<CastleSiegePendingReward>();
                    restored.CharacterId = own.CharacterId;
                    restored.ItemDefinitionId = own.ItemDefinitionId;
                }
                else
                {
                    break;
                }

                continue;
            }

            if (player.Inventory is not { } inventory)
            {
                continue;
            }

            var item = player.CreateStoredItem(template);
            if (!await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                continue;
            }

            // Stage pending reward deletion and commit item + deletion in one atomic transaction.
            await storage.DeleteAsync(reward).ConfigureAwait(false);
            bool? saved;
            var usedFallback = false;
            try
            {
                saved = await player.LeaveIfUnknownAsync(await player.PersistenceContext.SavePairAtomicallyAsync(storage).ConfigureAwait(false)).ConfigureAwait(false);
            }
            catch (NotSupportedException)
            {
                usedFallback = true;
                saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
                if (saved is true && !await storage.SaveChangesAsync().ConfigureAwait(false))
                {
                    logger.LogError("Delivered castle siege pending reward {Id} for character {CharacterId}, but failed to delete pending record.", reward.Id, character.Id);
                }
            }
            catch (PersistenceConflictException ex)
            {
                logger.LogWarning(ex, "Castle siege pending reward {RewardId} save conflicted; rolling back.", reward.Id);
                saved = false;
            }
#pragma warning disable CA1031 // Unknown commit state must disconnect without saving again.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Castle siege pending reward {RewardId} save threw unexpectedly; disconnecting player.", reward.Id);
                saved = await player.LeaveIfUnknownAsync(null).ConfigureAwait(false);
            }

            if (saved is true)
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
                ItemExpirySender.QueueItemExpiry(player, item);
            }
            else if (saved is false)
            {
                await inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                var restored = storage.CreateNew<CastleSiegePendingReward>();
                (restored.CharacterId, restored.ItemDefinitionId) = (reward.CharacterId, reward.ItemDefinitionId);
                if (usedFallback)
                {
                    await storage.SaveChangesAsync().ConfigureAwait(false);
                }
            }
            else
            {
                break;
            }
        }
    }
}
