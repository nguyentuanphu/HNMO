// <copyright file="GensRegister.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

using System.Globalization;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Gens;

/// <summary>
/// Changes what the players are in their gens. Membership and the counted kills belong to the stored data of the player, so they are
/// saved together with the character. Only the ranking has a context of its own, see <see cref="GensRanking"/>.
/// </summary>
public static class GensRegister
{
    /// <summary>Gets the settings.</summary>
    /// <param name="context">The running game.</param>
    /// <returns>The settings; <c>null</c> if there are no gens. The classic realm never has them.</returns>
    public static GensConfiguration? GetSettings(IGameContext context)
        => Seasons.SeasonRegistry.Get(context.Realm).SupportsGens && new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<GensFeaturePlugIn>() is { } feature ? feature.Settings : null;

    /// <summary>Determines whether the gens fight on a map.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <returns><c>true</c>, if they do.</returns>
    public static bool IsBattleZone(IGameContext context, short mapNumber) => GetSettings(context)?.IsBattleZone(mapNumber) is true;

    /// <summary>Finds what the character of a player is in its gens, and shows it.</summary>
    /// <param name="player">The player, who has just come into the world.</param>
    /// <returns>The task.</returns>
    public static ValueTask LoadAsync(Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        await FindAsync(player).ConfigureAwait(false);

        // Otherwise it's shown when the player comes to the map.
        if (player.CurrentMap is not null && GetGens(player) != GensType.None)
        {
            await ShowAsync(player).ConfigureAwait(false);
        }
    });

    /// <summary>Makes a player a member, and saves it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="gens">The gens.</param>
    /// <returns>What came of it; <c>null</c> if there are no gens.</returns>
    public static ValueTask<GensJoinResult?> JoinAsync(Player player, GensType gens) => player.RunPersistenceExclusiveAsync<GensJoinResult?>(async () =>
    {
        if (GetSettings(player.GameContext) is not { } settings || gens is not (GensType.Duprian or GensType.Vanert) || player.SelectedCharacter is not { } character)
        {
            return null;
        }

        await FindAsync(player).ConfigureAwait(false);
        var now = player.GameContext.Clock.UtcNow;
        var result = GetGens(player) != GensType.None ? GensJoinResult.AlreadyJoined
            : now - player.GensMember?.LeftAt < settings.RejoinWaitTime ? GensJoinResult.LeftRecently
            : player.Attributes![Stats.Level] < settings.MinimumLevel ? GensJoinResult.LevelTooLow
            : player.Party is not null ? GensJoinResult.InParty
            : player.IsGuildMaster ? GensJoinResult.GuildMaster
            : player.GuildStatus is not null ? GensJoinResult.GuildMember
            : GensJoinResult.Success;
        if (result != GensJoinResult.Success)
        {
            return result;
        }

        if (player.GensMember is not { } member)
        {
            member = player.PersistenceContext.CreateNew<GensMember>();
            member.CharacterId = character.Id;
            player.GensMember = member;
        }

        // The time of the last reward stays, so that nobody gets it twice in a month.
        (member.Gens, member.Contribution, member.Rank, member.RankingPosition, member.JoinedAt) = (gens, settings.StartingContribution, settings.StartingRank, 0, now);
        await player.SaveProgressAsync().ConfigureAwait(false);
        return result;
    });

    /// <summary>Takes a member out of its gens, and saves it. The entry stays.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static ValueTask LeaveAsync(Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.GensMember is { } member)
        {
            (member.Gens, member.Contribution, member.Rank, member.RankingPosition, member.LeftAt) = (GensType.None, 0, 0, 0, player.GameContext.Clock.UtcNow);
            await player.SaveProgressAsync().ConfigureAwait(false);
        }
    });

    /// <summary>Gives a member contribution points, for example as the reward of a quest.</summary>
    /// <param name="player">The player. Nothing happens if it belongs to no gens.</param>
    /// <param name="points">The points. Nothing happens if there are none.</param>
    /// <returns>The task.</returns>
    public static ValueTask AddContributionAsync(Player player, int points) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (points > 0 && GetSettings(player.GameContext) is { } settings)
        {
            await ChangeContributionAsync(player, points, settings).ConfigureAwait(false);
        }
    });

    /// <summary>Counts a kill in the battle zone.</summary>
    /// <param name="killer">The killer.</param>
    /// <param name="victim">The victim.</param>
    /// <returns>The task.</returns>
    /// <remarks>Each player is changed in an own turn, one after the other, so that two players who kill each other don't wait for each other.</remarks>
    public static async ValueTask CountKillAsync(Player killer, Player victim)
    {
        if (GetSettings(killer.GameContext) is not { } settings
            || killer.IsInDuel
            || victim.CurrentMap is not { } map
            || killer.CurrentMap != map
            || !settings.IsBattleZone(map.Definition.Number)
            || !AreRivals(killer, victim)
            || victim is not { GensMember.CharacterId: var victimId, Attributes: { } victimValues }
            || killer.Attributes is not { } killerValues)
        {
            return;
        }

        var levels = (Killer: (int)killerValues[Stats.Level], Victim: (int)victimValues[Stats.Level]);
        var kills = await killer.RunPersistenceExclusiveAsync(() => CountAsync(killer, victimId, settings)).ConfigureAwait(false);
        if (kills >= settings.AbuseLimitKillCount)
        {
            killer.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.GensKillAbuseLimitFormat, victim.Name));
            return;
        }

        if (kills >= settings.AbuseWarningKillCount)
        {
            killer.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.GensKillAbuseWarningFormat, victim.Name, kills, settings.AbuseLimitKillCount));
        }

        var (contribution, rank) = await victim.RunPersistenceExclusiveAsync(async () =>
        {
            if (victim.GensMember is not { Gens: not GensType.None } loser)
            {
                return (0, (byte)0);
            }

            var before = (loser.Contribution, loser.Rank);
            var (_, loss) = settings.GetKillContribution(levels.Killer, levels.Victim, 0, 0);
            await ChangeContributionAsync(victim, -loss, settings).ConfigureAwait(false);
            return before;
        }).ConfigureAwait(false);

        // It's saved even if there is no gain, because of the counted kill.
        await killer.RunPersistenceExclusiveAsync(async () =>
        {
            var gain = contribution < settings.MinimumVictimContribution || killer.GensMember is not { } winner
                ? 0
                : settings.GetKillContribution(levels.Killer, levels.Victim, winner.Rank, rank).KillerContribution;
            if (!await ChangeContributionAsync(killer, gain, settings).ConfigureAwait(false))
            {
                await killer.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Shows a player what it is in its gens.</summary>
    /// <param name="player">The player.</param>
    public static void ShowInfo(Player player)
    {
        player.ShownGensRank = player.GensMember is { } member ? (member.Rank, member.RankingPosition) : null;
        player.Show<IGensViewPlugIn>(x => x.ShowGensInfoAsync());
    }

    /// <summary>Gives the members in this game their new place in the ranking, and the rank which follows from it.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="ranking">The last ranking.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ApplyRankingAsync(IGameContext context, GensConfiguration settings, IReadOnlyDictionary<Guid, (GensType Gens, int Position)> ranking)
    {
        foreach (var player in await context.GetPlayersAsync().ConfigureAwait(false))
        {
            var hasChanged = false;
            await player.RunLoggedAsync(() => player.ChangeStoredDataAsync(
                () =>
                {
                    if (player.GensMember is not { } member || !ranking.TryGetValue(member.CharacterId, out var place) || place.Gens != member.Gens)
                    {
                        return;
                    }

                    member.RankingPosition = place.Position;
                    member.Rank = settings.GetRank(member.Contribution, place.Position);
                    hasChanged = player.ShownGensRank != (member.Rank, member.RankingPosition);
                },
                () => hasChanged ? ShowAsync(player) : default)).ConfigureAwait(false);
        }
    }

    /// <summary>Gets the gens of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The gens.</returns>
    internal static GensType GetGens(Player player) => player.GensMember?.Gens ?? GensType.None;

    /// <summary>Gets the gens of a member of a party.</summary>
    /// <param name="member">The member, who can have lost the connection.</param>
    /// <returns>The gens.</returns>
    internal static GensType GetGens(IPartyMember? member) => member switch
    {
        Player player => GetGens(player),
        OfflinePartyMember place => place.Gens,
        _ => GensType.None,
    };

    /// <summary>Determines whether two players belong to different gens.</summary>
    /// <param name="first">The first player.</param>
    /// <param name="second">The second player.</param>
    /// <returns><c>false</c> if one of them belongs to none.</returns>
    internal static bool AreRivals(IPartyMember first, IPartyMember second)
        => GetGens(first) is not GensType.None and var gens && GetGens(second) is not GensType.None and var other && gens != other;

    /// <summary>Shows a player what it is in its gens, and everybody else who sees it to which one it belongs.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask ShowAsync(Player player)
    {
        Player[] players = [player];
        ShowInfo(player);
        if (player.CurrentMap is { } map)
        {
            await map.NotifyAsync(player, x => x.ShowAsync<IAssignPlayersToGensPlugIn>(view => view.AssignPlayersToGensAsync(players))).ConfigureAwait(false);
        }
    }

    /// <summary>Looks for the entry of the character, if the player doesn't have it yet.</summary>
    private static async ValueTask FindAsync(Player player)
    {
        if (player.GensMember is not null || player.SelectedCharacter is not { } character)
        {
            return;
        }

        // The own context only finds it. The object itself has to belong to the data of the player.
        using var storage = GensRanking.Open<GensMember>(player.GameContext);
        if ((await storage.GetAsync<GensMember>().ConfigureAwait(false)).FirstOrDefault(x => x.CharacterId == character.Id) is { } found
            && await player.PersistenceContext.GetByIdAsync<GensMember>(found.Id).ConfigureAwait(false) is { } member
            && player.SelectedCharacter == character)
        {
            player.GensMember = member;
        }
    }

    /// <summary>Changes the contribution and the rank, saves the player, shows both and tells the real change. The caller has the turn of the player.</summary>
    /// <returns><c>false</c> if nothing has changed.</returns>
    private static async ValueTask<bool> ChangeContributionAsync(Player player, int points, GensConfiguration settings)
    {
        if (player.GensMember is not { Gens: not GensType.None } member)
        {
            return false;
        }

        var before = member.Contribution;
        member.Contribution = (int)Math.Clamp((long)before + points, 0, int.MaxValue);
        var change = member.Contribution - before;
        if (change == 0)
        {
            return false;
        }

        member.Rank = settings.GetRank(member.Contribution, member.RankingPosition);
        await player.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false);
        await ShowAsync(player).ConfigureAwait(false);
        player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, change > 0 ? PlayerMessage.GensContributionGainedFormat : PlayerMessage.GensContributionLostFormat, Math.Abs(change)));
        return true;
    }

    /// <summary>Counts a kill of the same victim. That's done even if the kill counts nothing else. It's stored with the next save of the killer.</summary>
    private static async ValueTask<int> CountAsync(Player killer, Guid victimId, GensConfiguration settings)
    {
        if (killer.GensMember is not { CharacterId: var killerId })
        {
            return int.MaxValue;
        }

        var now = killer.GameContext.Clock.UtcNow;
        var known = killer.GensKills.GetValueOrDefault(victimId);
        if (known is not null && !IsOver(known))
        {
            return Count(known);
        }

        // The ranking can have deleted an old entry, and must not do so before it's saved again.
        return await GensRanking.Get(killer.GameContext).RunAloneAsync(async () =>
        {
            using var storage = GensRanking.Open<GensAbuse>(killer.GameContext);
            var stored = (await storage.GetAsync<GensAbuse>().ConfigureAwait(false)).FirstOrDefault(x => x.KillerId == killerId && x.VictimId == victimId);
            var entry = stored is null ? null : await killer.PersistenceContext.GetByIdAsync<GensAbuse>(stored.Id).ConfigureAwait(false);
            if (entry is null)
            {
                if (known is not null)
                {
                    killer.PersistenceContext.Detach(known);
                }

                entry = killer.PersistenceContext.CreateNew<GensAbuse>();
                (entry.KillerId, entry.VictimId, entry.LastKillAt) = (killerId, victimId, DateTime.MinValue);
            }

            killer.GensKills[victimId] = entry;
            var result = Count(entry);
            await killer.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false);
            return result;
        }).ConfigureAwait(false);

        // Exactly after the time it still goes on.
        bool IsOver(GensAbuse entry) => now - entry.LastKillAt > settings.AbuseResetTime;

        int Count(GensAbuse entry)
        {
            entry.KillCount = IsOver(entry) ? 1 : entry.KillCount + 1;
            entry.LastKillAt = now;
            return entry.KillCount;
        }
    }
}
