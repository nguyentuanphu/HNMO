// <copyright file="ItemBoxDroppedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using static HNMO.GameLogic.PlugIns.IItemDropPlugIn;

/// <summary>
/// This plugin handles the drop of an item box, e.g. box of kundun.
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.ItemBoxDroppedPlugIn_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.ItemBoxDroppedPlugIn_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
[Guid("3D15D55D-EEFE-4B5F-89B1-6934AB3F0BEE")]
public sealed class ItemBoxDroppedPlugIn : IItemDropPlugIn
{
    /// <inheritdoc />
    public async ValueTask HandleItemDropAsync(Player player, Item sourceItem, Point target, ItemDropArguments cancelArgs)
    {
        // Without content for its level it isn't a box, e.g. a Wizard's Ring +0: it falls to the ground like any other item.
        if (sourceItem.Definition!.DropItems.Count <= 0
            || sourceItem.Definition!.DropItems.Where(di => di.SourceItemLevel == sourceItem.Level).ToList() is not { Count: > 0 } itemDropGroups)
        {
            return;
        }

        cancelArgs.WasHandled = true;
        if (itemDropGroups.Any(g => g.RequiredCharacterLevel > player.Level))
        {
            cancelArgs.Success = false;
            var requiredLevel = itemDropGroups.Max(g => g.RequiredCharacterLevel);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemBoxRequiresLevel), requiredLevel).ConfigureAwait(false);
            return;
        }

        cancelArgs.Success = true;
        var (item, droppedMoneyAmount, dropEffect) = player.GameContext.DropGenerator.GenerateItemDrop(itemDropGroups);
        if (droppedMoneyAmount is not null)
        {
            var droppedMoney = new DroppedMoney(droppedMoneyAmount.Value, player.Position, player.CurrentMap!) { IsFromTestSpeedUp = TestModeGameSpeed.IsFromSpeedUp([player]) };
            await player.CurrentMap!.AddAsync(droppedMoney).ConfigureAwait(false);
        }

        if (item is not null)
        {
            var activity = PlugIns.ActivityLog.ActivityLogPlugIn.Get(player.GameContext);
            if (activity?.ShouldRecordFloorItem(item) == true)
            {
                item.EnsureSerial();
            }

            var bound = BoundItemInheritance.FindBound([sourceItem]);
            BoundItemInheritance.BindResults(bound, [item], "ItemBox");

            // The opener and the party have the pickup priority, as for the drops of a monster.
            // K3: a bound box's reward is bound too, so only the opener may pick it up.
            IEnumerable<object> owners = bound is not null
                ? [player]
                : player.Party?.PartyList.ToArray<object>() ?? [player];
            var droppedItem = new DroppedItem(item, player.Position, player.CurrentMap!, player, owners);
            await player.CurrentMap!.AddAsync(droppedItem).ConfigureAwait(false);
            activity?.RecordLoot(player, item, $"Box={sourceItem.Definition.Name.ValueInNeutralLanguage}");
            ItemTrail.PublicItemTrailWriter.RecordEvent(player, item, "box", $"Box={sourceItem.Definition.Name.ValueInNeutralLanguage}");

            var seasonKey = HNMO.Interfaces.HnmoSeasonInstance.Current;
            var funCfg = LiveReload.QuirksAndFunSettingsStore.Load().FunLucky;
            var policy = DeveloperHub.EvaluateFeaturePolicy();
            if (FunMode.FunLuckyModeService.IsEnabled(seasonKey, policy, funCfg))
            {
                var roll = Rand.NextInt(0, 100);
                var luckyResult = FunMode.FunLuckyModeService.Default.TryRollLuckyDouble(
                    seasonKey,
                    policy,
                    funCfg,
                    FunMode.LuckyDoubleTrigger.JewelDrop,
                    item,
                    roll,
                    player.SelectedCharacter?.Name ?? "system");
                if (luckyResult.Triggered && luckyResult.ClonedItem is { } bonusItem)
                {
                    var bonusDrop = new DroppedItem(bonusItem, player.Position, player.CurrentMap!, player, owners);
                    await player.CurrentMap!.AddAsync(bonusDrop).ConfigureAwait(false);
                }
            }
        }

        if (dropEffect is not ItemDropEffect.Undefined)
        {
            await this.ShowDropEffectAsync(player, dropEffect).ConfigureAwait(false);
        }
    }

    private async ValueTask ShowDropEffectAsync(Player player, ItemDropEffect dropEffect)
    {
        if (dropEffect == ItemDropEffect.Swirl)
        {
            await player.InvokeViewPlugInAsync<IShowEffectPlugIn>(p => p.ShowEffectAsync(player, IShowEffectPlugIn.EffectType.Swirl)).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IShowItemDropEffectPlugIn>(p => p.ShowEffectAsync(dropEffect, player.Position)).ConfigureAwait(false);
        }
    }
}
