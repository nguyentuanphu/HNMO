// <copyright file="MonsterAiPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Holds monster chase, leash, and heal-on-leash configuration for the game server and Admin Panel.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MonsterAiPlugIn_Name), Description = nameof(PlugInResources.MonsterAiPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8F3B2A10-5C4E-4D92-B7A1-2E6F8C9D0315")]
public sealed class MonsterAiPlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<MonsterAiConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private const int PartyShareRangeTiles = 15;

    /// <summary>Gets the rules when the plug-in is switched off: no chase from afar, no leash (the behaviour before it).</summary>
    public static MonsterAiConfiguration Off { get; } = new()
    {
        ChaseAttacker = false,
        LeashToSpawnArea = false,
        HealToFullOnLeash = false,
        SplitExpByDamage = false,
        DropToTopDamageDealer = false,
        BossDamageRewardEnabled = false,
    };

    /// <inheritdoc />
    public MonsterAiConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets the rules of a game server. Settings-only plug-ins are found through the feature plug-in point: a plug-in
    /// which isn't a plug-in point's plug-in is never in <see cref="PlugInManager.GetActivePlugInsOf{TPlugIn}"/>.
    /// </summary>
    /// <param name="plugInManager">The game server's plug-in manager.</param>
    /// <returns>The rules; <see cref="Off"/> when the plug-in is switched off.</returns>
    public static MonsterAiConfiguration For(PlugInManager? plugInManager) =>
        plugInManager?.GetActivePlugInsOf<IFeaturePlugIn>().OfType<MonsterAiPlugIn>().FirstOrDefault() is { } plugIn
            ? plugIn.Configuration ?? new MonsterAiConfiguration()
            : Off;

    /// <summary>
    /// Computes per-player coin shares proportionally by damage dealt; party damage is pooled and split equally among
    /// eligible non-bot, online party members on <paramref name="bossMap"/> within range of <paramref name="bossPosition"/>,
    /// with one entry per account and zero extra for the last hit.
    /// </summary>
    /// <param name="damagers">The damage entries recorded on the boss.</param>
    /// <param name="bossMap">The map where the boss died.</param>
    /// <param name="bossPosition">The boss death position used for party-share range checks.</param>
    /// <param name="totalCoins">The total coin pool to distribute.</param>
    /// <returns>Ordered list of rewarded players and their coin amounts (one entry per account).</returns>
    public static IReadOnlyList<(Player Player, int Coins)> ComputeBossDamageRewards(
        IReadOnlyList<KeyValuePair<Player, long>> damagers,
        GameMap? bossMap,
        Point bossPosition,
        int totalCoins)
    {
        if (totalCoins <= 0 || damagers.Count == 0 || bossMap is null)
        {
            return [];
        }

        var activeDamagers = damagers
            .Where(kv => kv.Value > 0 && IsEligibleRecipient(kv.Key, bossMap))
            .ToList();
        if (activeDamagers.Count == 0)
        {
            return [];
        }

        var groups = activeDamagers
            .GroupBy(kv => (object?)kv.Key.Party ?? kv.Key)
            .Select(g => new { g.Key, Damage = g.Sum(x => x.Value), Entries = g.ToList() })
            .OrderByDescending(g => g.Damage)
            .ToList();
        var totalDamage = groups.Sum(g => g.Damage);
        if (totalDamage <= 0)
        {
            return [];
        }

        var groupCoins = new int[groups.Count];
        var allocated = 0;
        for (var i = 0; i < groups.Count; i++)
        {
            groupCoins[i] = (int)(totalCoins * (double)groups[i].Damage / totalDamage);
            allocated += groupCoins[i];
        }

        var remainder = totalCoins - allocated;
        for (var i = 0; i < remainder; i++)
        {
            groupCoins[i % groups.Count]++;
        }

        var byAccount = new Dictionary<string, (Player Player, int Coins)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < groups.Count; i++)
        {
            var pool = groupCoins[i];
            if (pool <= 0)
            {
                continue;
            }

            if (groups[i].Key is Party party)
            {
                var members = party.PartyList
                    .OfType<Player>()
                    .Where(m => IsEligibleRecipient(m, bossMap) && m.IsInRange(bossPosition, PartyShareRangeTiles))
                    .Distinct()
                    .ToList();
                if (members.Count == 0)
                {
                    members = groups[i].Entries
                        .Select(e => e.Key)
                        .Where(m => IsEligibleRecipient(m, bossMap) && m.IsInRange(bossPosition, PartyShareRangeTiles))
                        .Distinct()
                        .ToList();
                }

                if (members.Count == 0)
                {
                    continue;
                }

                var each = pool / members.Count;
                var rem = pool - (each * members.Count);
                for (var m = 0; m < members.Count; m++)
                {
                    var amt = each + (m < rem ? 1 : 0);
                    if (amt > 0 && members[m].Account?.LoginName is { Length: > 0 } login)
                    {
                        byAccount[login] = byAccount.TryGetValue(login, out var existing)
                            ? (existing.Player, existing.Coins + amt)
                            : (members[m], amt);
                    }
                }
            }
            else if (groups[i].Key is Player soloPlayer && soloPlayer.Account?.LoginName is { Length: > 0 } soloLogin)
            {
                byAccount[soloLogin] = byAccount.TryGetValue(soloLogin, out var existing)
                    ? (existing.Player, existing.Coins + pool)
                    : (soloPlayer, pool);
            }
        }

        return byAccount.Values.ToList();
    }

    /// <summary>Builds the idempotent coin-grant reference for one boss kill and account.</summary>
    /// <param name="killId">Unique identifier generated at the moment of boss death.</param>
    /// <param name="loginName">Recipient account login name.</param>
    /// <returns>The idempotent grant reference.</returns>
    public static string BuildBossDamageRewardReference(Guid killId, string loginName)
        => $"boss-dmg:{killId:N}:{loginName}";

    /// <summary>Awards boss damage-share coin rewards using a fixed kill reference, messaging only when coins are granted.</summary>
    /// <param name="boss">The killed boss.</param>
    /// <param name="killer">The killing player.</param>
    /// <param name="bossMap">The map where the boss died (captured before detached execution).</param>
    /// <param name="bossPosition">The position where the boss died (captured before detached execution).</param>
    /// <param name="damagers">Recorded damagers on the boss.</param>
    /// <param name="aiConfig">Active monster AI configuration.</param>
    /// <param name="killId">Unique identifier generated at the moment of boss death.</param>
    /// <returns>A task representing the award operation.</returns>
    public static async ValueTask AwardBossDamageRewardsAsync(
        AttackableNpcBase boss,
        Player killer,
        GameMap? bossMap,
        Point bossPosition,
        IReadOnlyList<KeyValuePair<Player, long>> damagers,
        MonsterAiConfiguration aiConfig,
        Guid killId)
    {
        if (HnmoSeasonInstance.IsClassic
            || !aiConfig.BossDamageRewardEnabled
            || aiConfig.BossDamageRewardCoins <= 0
            || !MissionCoinGranter.CoinRewardsAllowed(killer.GameContext))
        {
            return;
        }

        if (!Bots.BotFairnessRules.IsForbiddenBossOrGoldenMonster(killer.GameContext, boss.Definition, boss as Monster))
        {
            return;
        }

        var payouts = ComputeBossDamageRewards(damagers, bossMap, bossPosition, aiConfig.BossDamageRewardCoins);
        if (payouts.Count == 0)
        {
            return;
        }

        var coinLabel = aiConfig.BossDamageRewardCoinType.ToDisplayName();
        foreach (var (recipient, coins) in payouts)
        {
            var login = recipient.Account?.LoginName;
            if (string.IsNullOrWhiteSpace(login))
            {
                continue;
            }

            var grant = new CoinGrant(
                login,
                aiConfig.BossDamageRewardCoinType,
                coins,
                "Boss damage share",
                BuildBossDamageRewardReference(killId, login));
            var result = await MissionCoinGranter.GrantOnceAsync(killer.GameContext, grant, nameof(MonsterAiPlugIn)).ConfigureAwait(false);
            if (result == CoinGrantResult.Granted)
            {
                var isVi = recipient.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
                var msg = isVi
                    ? $"Thưởng sát thương boss: +{coins} {coinLabel}."
                    : $"Boss damage reward: +{coins} {coinLabel}.";
                await recipient.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
            }
        }
    }

    private static bool IsEligibleRecipient(Player player, GameMap bossMap) =>
        player.SelectedCharacter is not null
        && player.Account is { IsBot: false, LoginName.Length: > 0 }
        && player is not OfflinePlayer
        && player.CurrentMap == bossMap;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MonsterAiConfiguration();
}
