// <copyright file="GensRegister.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Gens;
using HNMO.Persistence;

/// <summary>Knows the members of the gens in one running game, and stores what changes for them.</summary>
/// <remarks>
/// Every change is stored at once in a context of its own, so that the ranking and other servers know it. Unconfirmed: that they
/// aren't stored together with the character. Members can only be found by reading all of them.
/// </remarks>
public sealed class GensRegister
{
    private static readonly ConditionalWeakTable<IGameContext, GensRegister> Registers = [];
    private readonly SemaphoreSlim _turn = new(1);
    private readonly IGameContext _context;

    private GensRegister(IGameContext context)
    {
        this._context = context;
    }

    /// <summary>Gets the register of a running game.</summary>
    /// <param name="context">The running game.</param>
    /// <returns>The register.</returns>
    public static GensRegister Get(IGameContext context) => Registers.GetValue(context, x => new(x));

    /// <summary>Gets the settings.</summary>
    /// <param name="context">The running game.</param>
    /// <returns>The settings; <c>null</c> if there are no gens. The classic realm never has them.</returns>
    public static GensConfiguration? GetSettings(IGameContext context)
        => context.Realm != RealmKind.Classic && new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<GensFeaturePlugIn>() is { } feature ? feature.Settings : null;

    /// <summary>Determines whether the gens fight on a map.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <returns><c>true</c>, if they do.</returns>
    public static bool IsBattleZone(IGameContext context, short mapNumber) => GetSettings(context)?.IsBattleZone(mapNumber) is true;

    /// <summary>Finds what the character of a player is in its gens, and shows it.</summary>
    /// <param name="player">The player, who has just come into the world.</param>
    /// <returns>The task.</returns>
    public ValueTask LoadAsync(Player player) => this.TakeTurnAsync(async () =>
    {
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        using var storage = this.Open<GensMember>();
        player.GensMember = (await storage.GetAsync<GensMember>().ConfigureAwait(false)).FirstOrDefault(x => x.CharacterId == character.Id);
        if (GetGens(player) != GensType.None)
        {
            await ShowAsync(player).ConfigureAwait(false);
        }
    });

    /// <summary>Makes a player a member.</summary>
    /// <param name="player">The player.</param>
    /// <param name="gens">The gens.</param>
    /// <returns>What came of it.</returns>
    /// <remarks>Unconfirmed: the order of the checks.</remarks>
    public async ValueTask<GensJoinResult?> JoinAsync(Player player, GensType gens)
    {
        if (GetSettings(this._context) is not { } settings || gens is not (GensType.Duprian or GensType.Vanert) || player.SelectedCharacter is not { } character)
        {
            return null;
        }

        GensJoinResult? result = null;
        await this.TakeTurnAsync(async () =>
        {
            var now = this._context.Clock.UtcNow;
            result = GetGens(player) != GensType.None ? GensJoinResult.AlreadyJoined
                : now - player.GensMember?.LeftAt < settings.RejoinWaitTime ? GensJoinResult.LeftRecently
                : player.Attributes![Stats.Level] < settings.MinimumLevel ? GensJoinResult.LevelTooLow
                : player.IsGuildMaster ? GensJoinResult.GuildMaster
                : player.GuildStatus is not null ? GensJoinResult.GuildMember
                : player.Party is not null ? GensJoinResult.InParty
                : GensJoinResult.Success;
            if (result != GensJoinResult.Success)
            {
                return;
            }

            using var storage = this.Open<GensMember>();
            var member = player.GensMember is { } known ? await storage.GetByIdAsync<GensMember>(known.Id).ConfigureAwait(false) : null;
            if (member is null)
            {
                member = storage.CreateNew<GensMember>();
                member.CharacterId = character.Id;
            }

            (member.Gens, member.Contribution, member.Rank, member.RankingPosition, member.JoinedAt) = (gens, settings.StartingContribution, settings.StartingRank, 0, now);
            await StoreAsync(storage).ConfigureAwait(false);
            player.GensMember = member;
        }).ConfigureAwait(false);
        return result;
    }

    /// <summary>Changes the stored member of a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="change">The change. It's made for the stored member, and for the one of the player.</param>
    /// <returns>The task.</returns>
    public ValueTask ChangeAsync(Player player, Action<GensMember> change) => this.TakeTurnAsync(async () =>
    {
        using var storage = this.Open<GensMember>();
        await ChangeAsync(storage, player, change).ConfigureAwait(false);
        await StoreAsync(storage).ConfigureAwait(false);
    });

    /// <summary>Counts a kill in the battle zone.</summary>
    /// <param name="killer">The killer.</param>
    /// <param name="victim">The victim.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the ranks stay until the next ranking, and nobody is told about a change of 0.</remarks>
    public ValueTask CountKillAsync(Player killer, Player victim) => this.TakeTurnAsync(async () =>
    {
        if (GetSettings(this._context) is not { } settings
            || victim.CurrentMap is not { } map
            || !settings.IsBattleZone(map.Definition.Number)
            || !AreRivals(killer, victim)
            || killer is not { GensMember: { } winner, Attributes: { } winnerValues }
            || victim is not { GensMember: { } loser, Attributes: { } loserValues })
        {
            return;
        }

        var kills = await this.CountAsync(winner.CharacterId, loser.CharacterId, settings).ConfigureAwait(false);
        if (kills >= settings.AbuseLimitKillCount)
        {
            Tell(killer, PlayerMessage.GensKillAbuseLimitFormat, victim.Name);
            return;
        }

        if (kills >= settings.AbuseWarningKillCount)
        {
            Tell(killer, PlayerMessage.GensKillAbuseWarningFormat, victim.Name, kills, settings.AbuseLimitKillCount);
        }

        if (loser.Contribution < 1)
        {
            return;
        }

        var (gain, loss) = settings.GetKillContribution((int)winnerValues[Stats.Level], (int)loserValues[Stats.Level], winner.Rank, loser.Rank);
        loss = Math.Min(loss, loser.Contribution);
        using var storage = this.Open<GensMember>();
        await ChangeAsync(storage, killer, x => x.Contribution += gain).ConfigureAwait(false);
        await ChangeAsync(storage, victim, x => x.Contribution = Math.Max(0, x.Contribution - loss)).ConfigureAwait(false);
        await StoreAsync(storage).ConfigureAwait(false);
        Tell(killer, PlayerMessage.GensContributionGainedFormat, gain);
        Tell(victim, PlayerMessage.GensContributionLostFormat, loss);
    });

    /// <summary>Gives all members their place in the ranking of their gens and their rank, and forgets old kills.</summary>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: that players in the game see their new rank at once.</remarks>
    public ValueTask MakeRankingAsync() => this.TakeTurnAsync(async () =>
    {
        if (GetSettings(this._context) is not { } settings)
        {
            return;
        }

        using (var storage = this.Open<GensMember>())
        {
            var members = (await storage.GetAsync<GensMember>().ConfigureAwait(false)).Where(x => x.Gens != GensType.None).ToList();
            foreach (var gens in members.GroupBy(x => x.Gens))
            {
                var position = 0;
                foreach (var member in gens.OrderByDescending(x => x.Contribution).ThenBy(x => x.JoinedAt).ThenBy(x => x.Id))
                {
                    member.RankingPosition = ++position;
                    member.Rank = settings.GetRank(member.Contribution, position);
                }
            }

            await StoreAsync(storage).ConfigureAwait(false);
            await this.RefreshPlayersAsync(members.ToDictionary(x => x.Id)).ConfigureAwait(false);
        }

        await this.ForgetKillsAsync(this._context.Clock.UtcNow - settings.AbuseResetTime).ConfigureAwait(false);
    });

    /// <summary>Gets the gens of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The gens.</returns>
    internal static GensType GetGens(Player player) => player.GensMember?.Gens ?? GensType.None;

    /// <summary>Determines whether two players belong to different gens.</summary>
    /// <param name="first">The first player.</param>
    /// <param name="second">The second player.</param>
    /// <returns><c>false</c> if one of them belongs to none.</returns>
    internal static bool AreRivals(Player first, Player second)
        => GetGens(first) is not GensType.None and var gens && GetGens(second) is not GensType.None and var other && gens != other;

    /// <summary>Shows a player and everybody who sees it what it is in its gens.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: that the player itself is told both.</remarks>
    internal static async ValueTask ShowAsync(Player player)
    {
        Player[] players = [player];
        player.Show<IGensViewPlugIn>(x => x.ShowGensInfoAsync());
        player.Show<IAssignPlayersToGensPlugIn>(x => x.AssignPlayersToGensAsync(players));
        if (player.CurrentMap is { } map)
        {
            await map.NotifyAsync(player, x => x.ShowAsync<IAssignPlayersToGensPlugIn>(view => view.AssignPlayersToGensAsync(players))).ConfigureAwait(false);
        }
    }

    private static async ValueTask ChangeAsync(IContext storage, Player player, Action<GensMember> change)
    {
        if (player.GensMember is not { } known || await storage.GetByIdAsync<GensMember>(known.Id).ConfigureAwait(false) is not { } stored)
        {
            return;
        }

        change(stored);
        player.GensMember = stored;
    }

    private static async ValueTask StoreAsync(IContext storage)
    {
        if (!await storage.SaveChangesAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("The gens couldn't be stored.");
        }
    }

    private static void Tell(Player player, string format, params object[] parameters)
        => player.ShowMessage(string.Format(CultureInfo.InvariantCulture, format, parameters));

    /// <summary>Counts a kill of the same victim. That's done even if the kill counts nothing else.</summary>
    private async ValueTask<int> CountAsync(Guid killerId, Guid victimId, GensConfiguration settings)
    {
        var now = this._context.Clock.UtcNow;
        using var storage = this.Open<GensAbuse>();
        var entry = (await storage.GetAsync<GensAbuse>().ConfigureAwait(false)).FirstOrDefault(x => x.KillerId == killerId && x.VictimId == victimId);
        if (entry is null)
        {
            entry = storage.CreateNew<GensAbuse>();
            (entry.KillerId, entry.VictimId, entry.LastKillAt) = (killerId, victimId, DateTime.MinValue);
        }

        entry.KillCount = now - entry.LastKillAt >= settings.AbuseResetTime ? 1 : entry.KillCount + 1;
        entry.LastKillAt = now;
        await StoreAsync(storage).ConfigureAwait(false);
        return entry.KillCount;
    }

    private async ValueTask ForgetKillsAsync(DateTime until)
    {
        using var storage = this.Open<GensAbuse>();
        foreach (var entry in (await storage.GetAsync<GensAbuse>().ConfigureAwait(false)).Where(x => x.LastKillAt <= until).ToList())
        {
            await storage.DeleteAsync(entry).ConfigureAwait(false);
        }

        await StoreAsync(storage).ConfigureAwait(false);
    }

    private async ValueTask RefreshPlayersAsync(IReadOnlyDictionary<Guid, GensMember> members)
    {
        foreach (var player in await this._context.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.GensMember is { } known && members.TryGetValue(known.Id, out var member))
            {
                player.GensMember = member;
                await player.RunLoggedAsync(() => ShowAsync(player)).ConfigureAwait(false);
            }
        }
    }

    private IContext Open<T>() => this._context.PersistenceContextProvider.CreateNewTypedContext(typeof(T), false, this._context.Configuration);

    private async ValueTask TakeTurnAsync(Func<ValueTask> work)
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            await work().ConfigureAwait(false);
        }
        finally
        {
            this._turn.Release();
        }
    }
}
