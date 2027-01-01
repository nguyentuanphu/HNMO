// <copyright file="HolidayGiftsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;
using Microsoft.Extensions.Logging;

/// <summary>
/// Drops configurable holiday gift boxes from regular monsters killed by real players within host-timezone
/// inclusive date windows, and provides an admin/event fireworks broadcast trigger.
/// </summary>
[Guid("C4A91F20-7B3E-4E12-8D5A-91F6B0E20059")]
[PlugIn]
[Display(Name = nameof(PlugInResources.HolidayGiftsPlugIn_Name), Description = nameof(PlugInResources.HolidayGiftsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class HolidayGiftsPlugIn :
    IFeaturePlugIn,
    IAttackableGotKilledPlugIn,
    ISupportCustomConfiguration<HolidayGiftsConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <inheritdoc />
    public HolidayGiftsConfiguration? Configuration { get; set; }

    /// <summary>Launches normal or seasonal fireworks at each online real player's location and returns the count notified.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="seasonal">If <c>true</c>, shows Christmas fireworks; otherwise normal fireworks.</param>
    /// <returns>The number of online real players notified.</returns>
    public static async ValueTask<int> TriggerFireworksAsync(IGameContext gameContext, bool seasonal = false)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        var effect = seasonal ? ItemDropEffect.ChristmasFireworks : ItemDropEffect.Fireworks;
        var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
        var notified = 0;

        foreach (var player in players)
        {
            if (BotFairnessRules.IsBot(player) || player.CurrentMap is null || player.SelectedCharacter is null)
            {
                continue;
            }

            await player.InvokeViewPlugInAsync<IShowItemDropEffectPlugIn>(v => v.ShowEffectAsync(effect, player.Position)).ConfigureAwait(false);
            notified++;
        }

        return notified;
    }

    /// <summary>Resolves a configured IANA or Windows time zone ID, falling back to the host's local time zone when empty or invalid.</summary>
    /// <param name="timeZoneId">The configured time zone ID, or empty/whitespace to use <see cref="TimeZoneInfo.Local"/>.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Local;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new HolidayGiftsConfiguration
    {
        Enabled = false,
        TimeZone = string.Empty,
        Rules = HolidayGiftCatalog.Entries
            .Select(e => new HolidayGiftDropRule
            {
                GiftKey = e.Key,
                Enabled = false,
                DropChancePercent = 1.0,
            })
            .ToList(),
    };

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true, Rules.Count: > 0 })
        {
            return;
        }

        if (killed is not Monster { Kind: CombatantKind.Monster, Event: null } monster || monster.CurrentMap is not { } map)
        {
            return;
        }

        if (killer is null || (killer as Player ?? killer.Owner as Player) is not { } player || BotFairnessRules.IsBot(player))
        {
            return;
        }

        var context = player.GameContext;
        if (context?.Configuration?.Items is not { Count: > 0 } items)
        {
            return;
        }

        var tz = ResolveTimeZone(cfg.TimeZone);
        var utcNow = context.Clock.UtcNow;
        if (utcNow.Kind != DateTimeKind.Utc)
        {
            utcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        }

        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz));
        var random = Rand.GetRandomizer();
        var mapNumber = map.Definition.Number;

        foreach (var rule in cfg.Rules)
        {
            if (rule is null || !rule.IsActiveOn(localDate))
            {
                continue;
            }

            if (rule.AllowedMapNumbers.Count > 0 && !rule.AllowedMapNumbers.Contains(mapNumber))
            {
                continue;
            }

            if (!HolidayGiftCatalog.TryGet(rule.GiftKey, out var entry) || entry is null)
            {
                continue;
            }

            if (context.Realm == RealmKind.Classic && !entry.IsClassicEligible)
            {
                continue;
            }

            var definition = FindEligibleItemDefinition(items, entry);
            if (definition is null)
            {
                continue;
            }

            var chance = rule.GetClampedDropChancePercent();
            if (chance <= 0.0)
            {
                continue;
            }

            if (chance < 100.0 && random.NextDouble() * 100.0 >= chance)
            {
                continue;
            }

            try
            {
                var giftItem = new TemporaryItem
                {
                    Definition = definition,
                    Level = entry.ItemLevel,
                    Durability = Math.Max((byte)1, definition.Durability),
                };
                var owners = KillDrops.GetOwners(player);
                var drop = new DroppedItem(giftItem, monster.Position, map, context.Configuration.ItemDropDuration, owners, context.Clock);
                await map.TryAddDropAsync(drop).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Holiday gift failures must never interrupt combat.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                player.Logger.LogWarning(ex, "Could not spawn holiday gift {GiftKey} on map {MapNumber}.", entry.Key, mapNumber);
            }

            // At most one holiday gift drops per monster kill; stop evaluating remaining rules.
            return;
        }
    }

    private static ItemDefinition? FindEligibleItemDefinition(ICollection<ItemDefinition> items, HolidayGiftCatalogEntry entry)
    {
        foreach (var item in items)
        {
            if (item.Group != entry.Group || item.Number != entry.Number)
            {
                continue;
            }

            if (!item.IsActive)
            {
                return null;
            }

            if (item.DropItems is null || !item.DropItems.Any(g => g.SourceItemLevel == entry.ItemLevel))
            {
                return null;
            }

            return item;
        }

        return null;
    }
}
