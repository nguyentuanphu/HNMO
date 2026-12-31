// <copyright file="MonsterAiPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;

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
    /// party members on <paramref name="bossMap"/> within range, with zero extra for the last hit.
    /// </summary>
    /// <param name="damagers">The damage entries recorded on the boss.</param>
    /// <param name="bossMap">The map where the boss died.</param>
    /// <param name="totalCoins">The total coin pool to distribute.</param>
    /// <returns>Ordered list of rewarded players and their coin amounts.</returns>
    public static IReadOnlyList<(Player Player, int Coins)> ComputeBossDamageRewards(
        IReadOnlyList<KeyValuePair<Player, long>> damagers,
        GameMap? bossMap,
        int totalCoins)
    {
        if (totalCoins <= 0 || damagers.Count == 0 || bossMap is null)
        {
            return [];
        }

        var activeDamagers = damagers
            .Where(kv => kv.Value > 0 && kv.Key.SelectedCharacter is not null && kv.Key.Account is not null && kv.Key.CurrentMap == bossMap)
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

        var rewards = new List<(Player Player, int Coins)>();
        for (var i = 0; i < groups.Count; i++)
        {
            var pool = groupCoins[i];
            if (pool <= 0)
            {
                continue;
            }

            if (groups[i].Key is Party party)
            {
                var rep = groups[i].Entries.OrderByDescending(e => e.Value).First().Key;
                var members = party.PartyList
                    .OfType<Player>()
                    .Where(m => m.SelectedCharacter is not null
                        && m.Account is not null
                        && m.CurrentMap == bossMap
                        && m.IsInRange(rep.Position, PartyShareRangeTiles))
                    .Distinct()
                    .ToList();
                if (members.Count == 0)
                {
                    members = groups[i].Entries.Select(e => e.Key).Distinct().ToList();
                }

                var each = pool / members.Count;
                var rem = pool - (each * members.Count);
                for (var m = 0; m < members.Count; m++)
                {
                    var amt = each + (m < rem ? 1 : 0);
                    if (amt > 0)
                    {
                        rewards.Add((members[m], amt));
                    }
                }
            }
            else if (groups[i].Key is Player soloPlayer)
            {
                rewards.Add((soloPlayer, pool));
            }
        }

        return rewards;
    }

    /// <summary>Awards boss damage-share coin rewards when enabled for a boss/golden monster kill.</summary>
    /// <param name="boss">The killed boss.</param>
    /// <param name="killer">The killing player.</param>
    /// <param name="damagers">Recorded damagers on the boss.</param>
    /// <param name="aiConfig">Active monster AI configuration.</param>
    /// <returns>A task representing the award operation.</returns>
    public static async ValueTask AwardBossDamageRewardsAsync(
        AttackableNpcBase boss,
        Player killer,
        IReadOnlyList<KeyValuePair<Player, long>> damagers,
        MonsterAiConfiguration aiConfig)
    {
        if (!aiConfig.BossDamageRewardEnabled || aiConfig.BossDamageRewardCoins <= 0)
        {
            return;
        }

        if (!Bots.BotFairnessRules.IsForbiddenBossOrGoldenMonster(killer.GameContext, boss.Definition, boss as Monster))
        {
            return;
        }

        var payouts = ComputeBossDamageRewards(damagers, boss.CurrentMap, aiConfig.BossDamageRewardCoins);
        if (payouts.Count == 0)
        {
            return;
        }

        var batchId = Guid.NewGuid().ToString("N")[..8];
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
                $"boss-dmg:{boss.Definition.Number}:{batchId}:{login}");
            await MissionCoinGranter.GrantRewardAsync(killer.GameContext, grant, nameof(MonsterAiPlugIn)).ConfigureAwait(false);
            var isVi = recipient.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            var msg = isVi
                ? $"Thưởng sát thương boss: +{coins} {aiConfig.BossDamageRewardCoinType}."
                : $"Boss damage reward: +{coins} {aiConfig.BossDamageRewardCoinType}.";
            await recipient.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MonsterAiConfiguration();
}
