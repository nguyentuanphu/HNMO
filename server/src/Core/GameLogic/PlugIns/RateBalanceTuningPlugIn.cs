// <copyright file="RateBalanceTuningPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Configures Soul/Life rates, max Life option cap, high-level Chaos Mix broadcast, Zen multiplier/table, party EXP bonuses, and class damage rates.</summary>
[Guid("9b42d1e8-6a3c-4f1d-8e55-1c7a2b9d4e20")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RateBalanceTuningPlugIn_Name), Description = nameof(PlugInResources.RateBalanceTuningPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class RateBalanceTuningPlugIn : IFeaturePlugIn, IRateTuning, ISupportCustomConfiguration<RateBalanceTuningConfiguration>, ISupportDefaultCustomConfiguration
{
    private const int MinPercent = 0;
    private const int MaxPercent = 100;

    /// <inheritdoc />
    public RateBalanceTuningConfiguration? Configuration { get; set; }

    /// <summary>Maps legacy <c>ChaosRatesPlugIn</c> settings into <paramref name="target"/> so host overrides survive upgrade.</summary>
    /// <param name="legacy">The legacy Chaos rates configuration, if present.</param>
    /// <param name="target">The destination <see cref="RateBalanceTuningConfiguration"/>.</param>
    public static void MapLegacyChaosRates(GameplayRules.ChaosRatesConfiguration? legacy, RateBalanceTuningConfiguration target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (legacy is not { Enabled: true })
        {
            return;
        }

        target.Enabled = true;
        target.OverrideChaosRates = true;
        foreach (var ov in legacy.RecipeOverrides)
        {
            if (ov.SuccessRateOverridePercent is { } pct)
            {
                target.ChaosRecipeRateOverrides[ov.RecipeNumber] = Math.Clamp(pct, MinPercent, MaxPercent);
            }
        }
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new RateBalanceTuningConfiguration();

    /// <inheritdoc />
    public (int Success, int LuckBonus) GetEffectiveSoulRates(Player player, int defaultSuccess, int defaultLuckBonus)
    {
        if (this.Configuration is not { Enabled: true, OverrideSoulRates: true } settings)
        {
            return (defaultSuccess, defaultLuckBonus);
        }

        return (Math.Clamp(settings.SoulSuccessRatePercent, MinPercent, MaxPercent), Math.Clamp(settings.SoulLuckBonusPercent, MinPercent, MaxPercent));
    }

    /// <inheritdoc />
    public (double Chance, int? MaximumLevel) GetEffectiveLifeOptionSettings(Player player, double defaultChance)
    {
        if (this.Configuration is not { Enabled: true } settings)
        {
            return (defaultChance, null);
        }

        var chance = settings.OverrideLifeRate ? Math.Clamp(settings.LifeSuccessRatePercent, MinPercent, MaxPercent) / 100.0 : defaultChance;
        var maxLevel = settings.MaxLifeOptionLevel > 0 ? settings.MaxLifeOptionLevel : (int?)null;
        return (chance, maxLevel);
    }

    /// <inheritdoc />
    public int GetEffectiveCraftingRate(Player player, byte craftingNumber, int successRate)
    {
        var rate = successRate;
        if (this.Configuration is { Enabled: true, OverrideChaosRates: true } settings)
        {
            if (settings.ChaosRecipeRateOverrides.TryGetValue(craftingNumber, out var overrideRate))
            {
                rate = overrideRate;
            }
            else
            {
                rate += settings.ChaosRateBonusPercent;
            }
        }

        return RateTuning.ApplyCraftingBonus(player, rate);
    }

    /// <inheritdoc />
    public int GetEventTicketBonus(Player player) => RateTuning.Instance.GetEventTicketBonus(player);

    /// <inheritdoc />
    public async ValueTask AnnounceCraftingAsync(Player player, Item item)
    {
        if (this.Configuration is not { Enabled: true, BroadcastHighLevelChaosMix: true } settings)
        {
            return;
        }

        var minLevel = Math.Clamp(settings.BroadcastMinChaosMixLevel, 10, 15);
        if (item.Level < minLevel)
        {
            return;
        }

        var itemName = item.Definition?.Name.ToString() ?? "Item";
        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        foreach (var recipient in players)
        {
            if (recipient.SelectedCharacter is not null)
            {
                recipient.ShowMessage(() => recipient.GetText(
                    $"{player.Name} created {itemName} +{item.Level} in Chaos Machine!",
                    $"{player.Name} đã ép thành công {itemName} +{item.Level}!"));
            }
        }
    }

    /// <summary>Determines whether <paramref name="craftingNumber"/> is currently locked by the enabled season-stage configuration.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="craftingNumber">The recipe number.</param>
    /// <returns><c>true</c> if stage-locked; otherwise <c>false</c>.</returns>
    internal static bool IsRecipeStageLocked(IGameContext? context, byte craftingNumber)
        => GetEnabledSettings(context) is { StageLockedCraftingNumbers.Count: > 0 } settings
            && settings.StageLockedCraftingNumbers.Contains(craftingNumber);

    /// <summary>Gets the active configuration when enabled, or <c>null</c>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The enabled configuration, if any.</returns>
    internal static RateBalanceTuningConfiguration? GetEnabledSettings(IGameContext? context)
        => context is not null
            && new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<RateBalanceTuningPlugIn>()?.Configuration is { Enabled: true } settings
            ? settings
            : null;

    /// <summary>Gets the active Zen drop multiplier when enabled, or 1.0.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The multiplier.</returns>
    internal static double GetZenMultiplier(IGameContext? context)
        => GetEnabledSettings(context) is { } settings ? Math.Clamp(settings.ZenDropMultiplierPercent, 10, 1000) / 100.0 : 1.0;

    /// <summary>Gets the Zen table override for <paramref name="map"/> when enabled.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="map">The map.</param>
    /// <returns>The Zen table entry, or <c>null</c>.</returns>
    internal static ZenTableEntry? GetZenTable(IGameContext? context, GameMap map)
    {
        if (GetEnabledSettings(context) is not { ZenTableEnabled: true } settings)
        {
            return null;
        }

        if (settings.ZenTable.FirstOrDefault(x => x.MapNumber == map.Definition.Number) is not { } entry)
        {
            return null;
        }

        var minimum = Math.Max(1, entry.MinimumZen);
        var maximum = Math.Max(minimum, entry.MaximumZen);
        var levelChance = settings.ZenTableMultiplyByMonsterLevel
            ? Math.Clamp(settings.ZenTableMultiplyChancePerTenThousand, 0, 10_000)
            : 0;
        return new ZenTableEntry(minimum, maximum, levelChance);
    }

    /// <summary>Gets the party EXP bonus selector for <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>A delegate returning the bonus multiplier for party size and set-party flag.</returns>
    internal static Func<int, bool, double> GetPartyBonus(IGameContext context)
        => (memberCount, isSetParty) =>
        {
            if (GetEnabledSettings(context) is { PartyExpBonuses.Count: > 0 } settings
                && settings.PartyExpBonuses.FirstOrDefault(x => x.PartySize == memberCount) is { } entry)
            {
                var percent = isSetParty && entry.DifferentClassesExpPercent > 0
                    ? entry.DifferentClassesExpPercent
                    : entry.ExpPercent;
                return Math.Max(0, percent) / 100.0;
            }

            return PartyExperience.DefaultBonus(memberCount, isSetParty);
        };

    /// <summary>Gets the class PvP/PvM damage adjustment for <paramref name="attacker"/>, if customized.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="attacker">The attacking combatant.</param>
    /// <returns>The <see cref="ClassDamagePercent"/> adjustment, or <c>null</c>.</returns>
    internal static ClassDamagePercent? GetClassDamageAdjustment(IGameContext context, ICombatant? attacker)
    {
        var attackingPlayer = attacker switch
        {
            Player p => p,
            { Kind: CombatantKind.Pet, Owner: Player owner } => owner,
            _ => null,
        };
        if (attackingPlayer?.SelectedCharacter?.CharacterClass is not { } cls
            || GetEnabledSettings(context) is not { } settings)
        {
            return null;
        }

        var classLine = PartyExperience.GetClassLine(cls.Number);
        var entry = settings.ClassDamageRates.FirstOrDefault(x => x.ClassLine == classLine);
        return entry is not null && (entry.PvpDamagePercent != 100 || entry.PvmDamagePercent != 100)
            ? new ClassDamagePercent(entry.PvpDamagePercent, entry.PvmDamagePercent)
            : null;
    }
}
