// <copyright file="QuestCompletionAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.Quest;
using HNMO.Persistence;

/// <summary>
/// A player action which implements the completion of a quest.
/// </summary>
public class QuestCompletionAction
{
    private readonly LogoutAction _logoutAction = new();

    /// <summary>
    /// Tries to completes the quest of the given group and number for the specified player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    public async ValueTask CompleteQuestAsync(Player player, short group, short number)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        var questState = player.GetQuestState(group, number);
        var activeQuest = questState?.ActiveQuest;
        if (activeQuest is null)
        {
            player.Logger.LogDebug("Failed, no active quest");
            return;
        }

        if (!activeQuest.IsAvailableInRealm())
        {
            player.Logger.LogDebug("Failed, quest {0}:{1} is not available in this realm.", activeQuest.Group, activeQuest.Number);
            return;
        }

        if (player.OpenedNpc?.Definition is not { } openedNpc
            || (!openedNpc.Quests.Contains(activeQuest)
                && (activeQuest.QuestGiver is null || !Equals(openedNpc, activeQuest.QuestGiver) || openedNpc.Number != activeQuest.QuestGiver.Number)))
        {
            player.Logger.LogDebug("Failed, quest giver NPC dialog is not open.");
            return;
        }

        // Stacks count by their pieces. Worn and locked items aren't handed in.
        // The requirements of a certain level pick first, so that one of any level doesn't take the item which they need.
        var requiredPieces = new List<ItemCostPieces>();
        foreach (var requiredItem in activeQuest.RequiredItems.OrderBy(r => r.GetRequiredItemLevel() is null))
        {
            if (ItemCosts.Pick(player.Inventory?.Items ?? [], requiredItem.MatchesItem, requiredItem.MinimumNumber, item => ItemCosts.IsLocked(player, item), requiredPieces) is { } pieces)
            {
                requiredPieces.AddRange(pieces);
                continue;
            }

            var requiredLevel = requiredItem.GetRequiredItemLevel() ?? 0;
            player.Logger.LogDebug("Failed, required item not found: {0}", requiredItem.Item!.GetNameForLevel(requiredLevel));
            await ItemCosts.TellLockedAsync(player, requiredItem.MatchesItem).ConfigureAwait(false);
            return;
        }

        foreach (var requiredKills in activeQuest.RequiredMonsterKills)
        {
            var currentKillCount = questState!.RequirementStates.FirstOrDefault(r => object.Equals(r.Requirement, requiredKills))?.KillCount ?? 0;
            if (currentKillCount >= requiredKills.MinimumNumber)
            {
                continue;
            }

            player.Logger.LogDebug("Failed, required kills of monster {0}: {1}/{2};", requiredKills.Monster?.Designation, currentKillCount, requiredKills.MinimumNumber);
            return;
        }

        if (activeQuest.RequiresClientAction && !questState!.ClientActionPerformed)
        {
            player.Logger.LogDebug("Failed, client action not performed.");
            return;
        }

        if (activeQuest.EvolvesIntoInactiveClass(player))
        {
            player.Logger.LogDebug("Failed, the quest evolves into the inactive class {0}.", player.SelectedCharacter?.CharacterClass?.NextGenerationClass);
            return;
        }

        if (activeQuest.Rewards.Any(r => r.RewardType == QuestRewardType.Item && r.ItemReward?.Definition is { IsActive: false }))
        {
            player.Logger.LogWarning("Quest {Group}:{Number} has an inactive item reward and cannot be completed in this realm.", activeQuest.Group, activeQuest.Number);
            return;
        }

        // Rewards which can't be given are refused here, before the required items are taken.
        if (GetInvalidReward(player, activeQuest) is { } invalidReward)
        {
            player.Logger.LogError("Failed, the reward {RewardType} of quest {Group}:{Number} can't be given to player {Player}.", invalidReward.RewardType, activeQuest.Group, activeQuest.Number, player);
            return;
        }

        var moneyReward = activeQuest.Rewards.Where(r => r.RewardType == QuestRewardType.Money).Sum(r => (long)r.Value);
        if (moneyReward > 0 && (moneyReward > int.MaxValue || !player.CanAddMoney((int)moneyReward)))
        {
            player.Logger.LogDebug("Refused, the money reward {0} exceeds the money limit of the inventory.", moneyReward);
            await player.InvokeViewPlugInAsync<IQuestCompletionResponsePlugIn>(p => p.MoneyLimitReachedAsync(activeQuest)).ConfigureAwait(false);
            return;
        }

        var itemRewards = activeQuest.Rewards
            .Where(r => r.RewardType == QuestRewardType.Item && r.ItemReward is not null)
            .Select(r => r.ItemReward!)
            .ToList();
        if (itemRewards.Count > 0 && !await CanFitAllRewardItemsAsync(player, itemRewards).ConfigureAwait(false))
        {
            player.Logger.LogDebug("Refused, insufficient inventory space for {0} quest item reward(s) at real dimensions.", itemRewards.Count);
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Túi đồ không đủ chỗ trống để nhận vật phẩm thưởng nhiệm vụ."
                : "Not enough space in your bag for the quest reward item(s).").ConfigureAwait(false);
            return;
        }

        // Complete the quest, take required items, grant all rewards, clear state, and save ONCE under the persistence lock.
        // Client notifications and rare Gremory Case fallbacks are deferred until AFTER the save succeeds.
        var afterSaveActions = new List<Func<ValueTask>>();
        var fallbackGremoryItems = new List<GremoryCaseItem>();
        var saveOutcome = await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!ReferenceEquals(questState!.ActiveQuest, activeQuest))
            {
                return "stale";
            }

            if (itemRewards.Count > 0 && !await CanFitAllRewardItemsAsync(player, itemRewards).ConfigureAwait(false))
            {
                return "no_space";
            }

            questState.SetFinished(activeQuest);
            await ItemCosts.TakeAsync(player, requiredPieces).ConfigureAwait(false);

            // K3: a bound item handed in makes the item rewards bound (the tag outlives the destroyed item).
            var boundSource = BoundItemInheritance.FindBound(requiredPieces.Select(p => p.Item));
            foreach (var reward in activeQuest.Rewards)
            {
                await AddRewardAsync(player, reward, activeQuest, boundSource, afterSaveActions, fallbackGremoryItems).ConfigureAwait(false);
            }

            await questState.ClearAsync(player.PersistenceContext).ConfigureAwait(false);

            if (player.IsEveryItemStored)
            {
                bool saved;
                try
                {
                    saved = await player.SaveProgressAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    player.Logger.LogError(ex, "Saving quest completion {Group}:{Number} failed for {Player}.", activeQuest.Group, activeQuest.Number, player);
                    saved = false;
                }

                if (!saved)
                {
                    return "save_failed";
                }
            }

            return "saved";
        }).ConfigureAwait(false);

        if (saveOutcome == "stale")
        {
            return;
        }

        if (saveOutcome == "no_space")
        {
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Túi đồ không đủ chỗ trống để nhận vật phẩm thưởng nhiệm vụ."
                : "Not enough space in your bag for the quest reward item(s).").ConfigureAwait(false);
            return;
        }

        if (saveOutcome == "save_failed")
        {
            // Never leave a mutated bag/quest state in memory where a later save could write it or tell the client it worked.
            player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, player.SelectedCharacter?.GetId() ?? Guid.Empty);
            return;
        }

        // Only after the save succeeded: queue any rare fallback items into Gremory Case and notify the client.
        var activity = PlugIns.ActivityLog.ActivityLogPlugIn.Get(player.GameContext);
        foreach (var fallbackItem in fallbackGremoryItems)
        {
            var queued = false;
            if (player.Account is { } account && player.SelectedCharacter is { } character)
            {
                var accountId = account.GetId();
                if (accountId != Guid.Empty)
                {
                    var addResult = await GremoryCaseStore.AddAsync(
                        player.GameContext.PersistenceContextProvider,
                        player.GameContext.Configuration,
                        accountId,
                        GremoryCaseStorage.Character,
                        character.GetId(),
                        character.Name,
                        fallbackItem,
                        GremoryCaseSource.Other,
                        expiresInDays: 0,
                        gift: null,
                        operationSource: "quest-reward",
                        logger: player.Logger).ConfigureAwait(false);
                    queued = addResult.Added;
                }
            }

            if (queued)
            {
                var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                await player.ShowBlueMessageAsync(isVi
                    ? "Túi đồ đầy nên vật phẩm thưởng nhiệm vụ đã được gửi vào Hộp thư quà (Gremory Case)."
                    : "Your bag was full, so the quest reward item was sent to your Gremory Case.").ConfigureAwait(false);
            }
            else
            {
                player.Logger.LogWarning("Quest reward item ({Group}:{Number}) of player {Player} could not be placed in bag or Gremory Case after save.", fallbackItem.Group, fallbackItem.Number, player);
            }
        }

        foreach (var action in afterSaveActions)
        {
            await action().ConfigureAwait(false);
        }

        await player.InvokeViewPlugInAsync<IQuestCompletionResponsePlugIn>(p => p.QuestCompletedAsync(activeQuest)).ConfigureAwait(false);

        // The attributes are built for the class when the character enters the game. Without entering again,
        // the new master class gets no master experience.
        if (activeQuest.Rewards.Any(r => r.RewardType == QuestRewardType.CharacterEvolutionSecondToThird))
        {
            await this._logoutAction.LogoutAsync(player, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Simulates placing all quest reward items in their real dimensions onto a copy of the player's bag
    /// (including unlocked inventory extensions) before any required item is taken or state is mutated.
    /// </summary>
    private static async ValueTask<bool> CanFitAllRewardItemsAsync(Player player, IReadOnlyList<Item> rewardItems)
    {
        if (player.Inventory is not { } inventory || player.SelectedCharacter is null)
        {
            return false;
        }

        var copyStorage = new HNMO.Persistence.BasicModel.ItemStorage();
        foreach (var existing in inventory.ItemStorage.Items)
        {
            if (existing.Definition is null)
            {
                continue;
            }

            copyStorage.Items.Add(new HNMO.Persistence.BasicModel.Item
            {
                Definition = existing.Definition,
                ItemSlot = existing.ItemSlot,
                Durability = existing.Durability,
            });
        }

        var boxes = new List<Storage>
        {
            new(InventoryConstants.GetInventorySize(0), InventoryConstants.EquippableSlotsCount, 0, copyStorage, throwOnOverflow: false),
        };
        var extCount = player.SelectedCharacter.InventoryExtensions;
        if (extCount > 0)
        {
            var sizePerExtension = InventoryConstants.RowsOfOneExtension * InventoryConstants.RowSize;
            for (var i = 0; i < extCount; i++)
            {
                var offset = InventoryConstants.FirstExtensionItemSlotIndex + (i * sizePerExtension);
                boxes.Add(new Storage(sizePerExtension, 0, offset, copyStorage, throwOnOverflow: false));
            }
        }

        foreach (var rewardItem in rewardItems)
        {
            if (rewardItem.Definition is null)
            {
                return false;
            }

            var placeholder = new HNMO.Persistence.BasicModel.Item
            {
                Definition = rewardItem.Definition,
                Durability = rewardItem.Definition.Durability,
            };
            var placed = false;
            foreach (var box in boxes)
            {
                if (await box.AddItemAsync(placeholder).ConfigureAwait(false))
                {
                    placed = true;
                    break;
                }
            }

            if (!placed)
            {
                return false;
            }
        }

        return true;
    }

    private static QuestReward? GetInvalidReward(Player player, QuestDefinition quest)
    {
        return quest.Rewards.FirstOrDefault(reward => reward.RewardType switch
        {
            QuestRewardType.Item => reward.ItemReward?.Definition is null,
            QuestRewardType.CharacterEvolutionFirstToSecond or QuestRewardType.CharacterEvolutionSecondToThird => player.SelectedCharacter?.CharacterClass?.NextGenerationClass is null,
            _ => false,
        });
    }

    /// <summary>
    /// Changes the class of the character to its next generation, also in the running attribute system.
    /// </summary>
    private static void EvolveCharacterClass(Player player)
    {
        var previousClass = player.SelectedCharacter!.CharacterClass ?? throw new InvalidOperationException("The character has no class");
        player.SelectedCharacter.CharacterClass = previousClass.NextGenerationClass
                                                  ?? throw new InvalidOperationException("Current character class has no next generation");
        player.ApplyCharacterClassChange(previousClass);
    }

    private static async ValueTask AddRewardAsync(
        Player player,
        QuestReward reward,
        QuestDefinition quest,
        HNMO.Interfaces.GiftItemTag? boundSource,
        List<Func<ValueTask>> afterSaveActions,
        List<GremoryCaseItem> fallbackGremoryItems)
    {
        switch (reward.RewardType)
        {
            case QuestRewardType.Attribute:
                var attribute = player.SelectedCharacter!.Attributes.FirstOrDefault(a => object.Equals(a.Definition, reward.AttributeReward));
                if (attribute is null)
                {
                    attribute = player.PersistenceContext.CreateNew<StatAttribute>(reward.AttributeReward, 0);
                    player.SelectedCharacter.Attributes.Add(attribute);

                    // The attribute system of the player read the stats of the character when it entered the game.
                    player.Attributes?.TryAddStatAttribute(attribute);
                }

                attribute.Value += reward.Value;

                // Compensate level-up points when doing a quest at a later level.
                // After a reset, the character can be below the level of the quest: that must not take points away.
                if (attribute.Definition == Stats.PointsPerLevelUp)
                {
                    var playerLevel = (int)player.Attributes![Stats.Level];
                    player.SelectedCharacter.LevelUpPoints += Math.Max(0, playerLevel - quest.MinimumCharacterLevel) * reward.Value;
                }

                var capturedAttribute = attribute;
                afterSaveActions.Add(() => player.InvokeViewPlugInAsync<ILegacyQuestRewardPlugIn>(p => p.ShowAsync(player, QuestRewardType.Attribute, reward.Value, capturedAttribute.Definition)));
                break;
            case QuestRewardType.Item:
                if (reward.ItemReward?.Definition is { IsActive: false })
                {
                    break;
                }

                var item = player.PersistenceContext.CreateNew<Item>();
                item.AssignValues(reward.ItemReward ?? throw new InvalidOperationException($"Reward {reward.GetId()} is defined as item reward, but has no item assigned"));
                // The definition is a reusable template. Each reward delivery is a separate item.
                item.Serial = null;
                item.SetFullDurability();
                item.EnsureSerial();
                HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.BindResults(boundSource, [item], "QuestReward");
                var activity = PlugIns.ActivityLog.ActivityLogPlugIn.Get(player.GameContext);
                if (await player.Inventory!.AddItemAsync(item).ConfigureAwait(false))
                {
                    afterSaveActions.Add(async () =>
                    {
                        activity?.RecordGrant(player, item, $"Quest={quest.Name.ValueInNeutralLanguage}");
                        ItemTraceHelper.RecordOrigin(item, HNMO.Interfaces.ItemOriginKinds.Quest, quest.Name.ValueInNeutralLanguage ?? string.Empty, player);
                        await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
                    });
                }
                else
                {
                    // Never drop quest reward items on the ground or lose them: defer Gremory Case queueing until after the save succeeds.
                    fallbackGremoryItems.Add(GremoryCaseItem.From(item));
                    player.PersistenceContext.Detach(item);
                }

                break;
            case QuestRewardType.LevelUpPoints:
                player.SelectedCharacter!.LevelUpPoints += reward.Value;
                afterSaveActions.Add(() => player.InvokeViewPlugInAsync<ILegacyQuestRewardPlugIn>(p => p.ShowAsync(player, QuestRewardType.LevelUpPoints, reward.Value, null)));
                break;
            case QuestRewardType.CharacterEvolutionFirstToSecond:
                EvolveCharacterClass(player);
                afterSaveActions.Add(() => player.ForEachWorldObserverAsync<ILegacyQuestRewardPlugIn>(
                    p => p.ShowAsync(
                        player,
                        QuestRewardType.CharacterEvolutionFirstToSecond,
                        reward.Value,
                        null),
                    true));
                break;
            case QuestRewardType.CharacterEvolutionSecondToThird:
                EvolveCharacterClass(player);
                afterSaveActions.Add(async () =>
                {
                    await player.ForEachWorldObserverAsync<ILegacyQuestRewardPlugIn>(
                        p => p.ShowAsync(
                            player,
                            QuestRewardType.CharacterEvolutionSecondToThird,
                            reward.Value,
                            null),
                        true).ConfigureAwait(false);
                    await player.InvokeViewPlugInAsync<IUpdateMasterStatsPlugIn>(p => p.SendMasterStatsAsync()).ConfigureAwait(false);
                });
                break;
            case QuestRewardType.Experience:
                await player.AddExperienceAsync(reward.Value, null).ConfigureAwait(false);
                break;
            case QuestRewardType.Money:
                player.TryAddMoney(reward.Value);
                afterSaveActions.Add(() => player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()));
                break;
            case QuestRewardType.GensAttribution:
                if (reward.Value <= 0)
                {
                    break;
                }

                var gensConfig = GensFeaturePlugIn.GetConfiguration(player.GameContext);
                var gainedGens = 0;
                if (await player.GetGensMemberAsync().ConfigureAwait(false) is { Gens: not GensType.None } member)
                {
                    var previousContribution = member.Contribution;
                    member.Contribution = Math.Max(member.Contribution + reward.Value, 0);
                    if (gensConfig is not null)
                    {
                        member.Rank = gensConfig.GetRank(member.Contribution, member.RankingPosition);
                    }

                    gainedGens = member.Contribution - previousContribution;
                }

                if (gainedGens > 0)
                {
                    var capturedGens = gainedGens;
                    afterSaveActions.Add(async () =>
                    {
                        await player.ShowChangedGensAsync().ConfigureAwait(false);
                        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GensContributionGainedFormat), capturedGens).ConfigureAwait(false);
                    });
                }

                break;
            case QuestRewardType.Skill:
                if (reward.SkillReward is not { } skill)
                {
                    player.Logger.LogError("Reward has no skill defined.");
                    return;
                }

                if (player.SkillList is not { } skillList)
                {
                    player.Logger.LogError("Can't reward the skill; SkillList is null.");
                    return;
                }

                if (!skillList.ContainsSkill(skill.Number.ToUnsigned()))
                {
                    await skillList.AddLearnedSkillAsync(skill).ConfigureAwait(false);
                    afterSaveActions.Add(() => player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SkillLearned), skill.Name.GetTranslation(player.Culture)));
                }
                else
                {
                    player.Logger.LogWarning($"Skill {skill} is already learned.");
                }

                break;
            default:
                player.Logger.LogWarning("Unknown reward type: {0}", reward.RewardType);
                break;
        }
    }
}
