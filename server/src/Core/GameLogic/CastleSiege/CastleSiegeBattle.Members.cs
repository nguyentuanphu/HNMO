// <copyright file="CastleSiegeBattle.Members.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Collections.Concurrent;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;
using Guild = HNMO.DataModel.Entities.Guild;

/// <content>The players on the map: their sides, the time for which they fight, what they see and what they get.</content>
public sealed partial class CastleSiegeBattle
{
    private const int MaximumShownPlayers = 1000;
    private const int FirstEffectNumber = (int)CastleSiegeMagicEffectNumber.Defense - (int)CastleSiegeJoinSide.Defense;
    private static readonly TimeSpan MiniMapInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan EffectTime = TimeSpan.FromDays(7);
    private readonly ConcurrentDictionary<Player, Fighter> _members = new();
    private readonly ConcurrentDictionary<Player, short> _effects = new();
    private readonly ConcurrentDictionary<Guid, TimeSpan> _presence = new();
    private DateTime _begin;
    private DateTime _nextMiniMap;

    /// <summary>Gets the side of a player who is on the map.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The side.</returns>
    public CastleSiegeJoinSide GetSide(Player player) => this._members.GetValueOrDefault(player)?.Side ?? CastleSiegeJoinSide.None;

    /// <summary>Gets the side for which something fights. That of a pet is the one of its owner.</summary>
    private CastleSiegeJoinSide GetSide(IAttackable target)
        => target is CastleSiegeStructure structure ? structure.Side : (target as Player ?? target.Owner as Player) is { } player ? this.GetSide(player) : CastleSiegeJoinSide.None;

    private async ValueTask RefreshMembersAsync(GameMap map)
    {
        var players = map.GetObjects().OfType<Player>().ToHashSet();
        foreach (var player in this._members.Keys.Union(this._effects.Keys).Where(x => !players.Contains(x)))
        {
            if (this._members.TryRemove(player, out var fighter) && this._isRunning)
            {
                this.CountPresence(fighter);
            }

            await this.ChangeEffectAsync(player, CastleSiegeJoinSide.None).ConfigureAwait(false);
        }

        foreach (var player in players)
        {
            await this.RefreshAsync(player, false).ConfigureAwait(false);
        }
    }

    private async ValueTask RefreshAsync(Player player, bool isNew)
    {
        var member = await CastleSiegeMember.FindAsync(player).ConfigureAwait(false);
        var fighter = new Fighter(member is null ? CastleSiegeJoinSide.None : this._siege.GetSide(member), member, player.SelectedCharacter?.Id, this.Clock.UtcNow);
        var previous = this._members.GetValueOrDefault(player);
        this._members[player] = fighter;
        if (previous is not null && this._isRunning)
        {
            this.CountPresence(previous);
        }

        if (isNew || fighter.Side != (previous?.Side ?? CastleSiegeJoinSide.None))
        {
            player.Show<ICastleSiegeJoinSidePlugIn>(x => x.ShowJoinSideAsync(fighter.Side));
        }

        // Nobody gets an effect after the fight, but who has one keeps it until the end of the cycle.
        var hasEffect = this._siege.State is CastleSiegeState.Ready or CastleSiegeState.Start || this._effects.ContainsKey(player);
        await this.ChangeEffectAsync(player, hasEffect ? fighter.Side : CastleSiegeJoinSide.None).ConfigureAwait(false);
    }

    private async ValueTask ChangeEffectAsync(Player player, CastleSiegeJoinSide side)
    {
        var wanted = side == CastleSiegeJoinSide.None ? (short)0 : (short)(FirstEffectNumber + (int)side);
        var current = this._effects.GetValueOrDefault(player);
        if (current == wanted)
        {
            return;
        }

        if (current != 0)
        {
            this._effects.TryRemove(player, out _);
            await player.RunLoggedAsync(async () => await player.MagicEffectList.RemoveEffectAsync(current).ConfigureAwait(false)).ConfigureAwait(false);
        }

        if (wanted != 0)
        {
            this._effects[player] = wanted;

            // Whatever the settings say, it doesn't end at a death, and the others see it, but not how long it lasts.
            var definition = this._gameContext.Configuration.MagicEffects.FirstOrDefault(x => x.Number == wanted);
            var powerUps = definition is null ? null : player.CreateOwnEffect(definition)?.PowerUps;
            var own = new MagicEffectDefinition { Number = wanted, Name = definition?.Name ?? string.Empty, SubType = definition?.SubType ?? 0, InformObservers = true };
            var effect = new MagicEffect(own, EffectTime, powerUps ?? []);
            await player.RunLoggedAsync(() => player.MagicEffectList.AddEffectAsync(effect)).ConfigureAwait(false);
        }
    }

    private async ValueTask RemoveEffectsAsync()
    {
        foreach (var player in this._effects.Keys)
        {
            await this.ChangeEffectAsync(player, CastleSiegeJoinSide.None).ConfigureAwait(false);
        }
    }

    /// <summary>Moves living players to the places of their sides. Who has none goes to the usual safe zone.</summary>
    private async ValueTask MoveToStartAsync(Func<CastleSiegeJoinSide, bool> isMoved)
    {
        foreach (var (player, fighter) in this._members.Where(x => x.Key.IsAlive && isMoved(x.Value.Side)).ToList())
        {
            await player.RunLoggedAsync(async () =>
            {
                if (fighter.Side == CastleSiegeJoinSide.None)
                {
                    await player.WarpToSafezoneAsync().ConfigureAwait(false);
                }
                else if (this.GetStartGate(fighter.Side) is { } gate)
                {
                    await player.WarpToAsync(gate).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Counts the time of a character since it was looked at. It stays after a change of the side and after leaving the map.</summary>
    private void CountPresence(Fighter fighter)
    {
        var time = this.Clock.UtcNow - (fighter.Seen > this._begin ? fighter.Seen : this._begin);
        if (fighter is { Side: not CastleSiegeJoinSide.None, Member: not null, CharacterId: { } id } && time > TimeSpan.Zero)
        {
            this._presence.AddOrUpdate(id, time, (_, before) => before + time);
        }
    }

    private void ShowMiniMap(DateTime now)
    {
        if (now < this._nextMiniMap)
        {
            return;
        }

        this._nextMiniMap = now + MiniMapInterval;
        var places = this._members
            .Where(x => x.Value.Side != CastleSiegeJoinSide.None)
            .Select(x => (x.Value.Side, x.Key.Position))
            .ToLookup(x => x.Side, x => new CastleSiegeMiniMapPlayerInfo(x.Position.X, x.Position.Y));
        CastleSiegeMiniMapNpcInfo[] structures =
        [
            .. this._placed.Select(x => x.SpawnedInstance).OfType<CastleSiegeStructure>().Where(x => x.IsAlive).OrderByDescending(x => x is CastleSiegeGate)
                .Select(x => new CastleSiegeMiniMapNpcInfo(x is CastleSiegeGate, x.Position.X, x.Position.Y)),
        ];
        foreach (var (player, fighter) in this._members.Where(x => x.Value is { Side: not CastleSiegeJoinSide.None, Member.IsAllianceMaster: true }))
        {
            CastleSiegeMiniMapPlayerInfo[] own = [.. places[fighter.Side].Take(MaximumShownPlayers)];
            player.Show<ICastleSiegeMiniMapPlugIn>(x => x.ShowPlayerPositionsAsync(own));
            player.Show<ICastleSiegeMiniMapPlugIn>(x => x.ShowNpcPositionsAsync(structures));
        }
    }

    /// <summary>Gives the guilds of the side which has the castle at the end their score, whether somebody of them is online or not.</summary>
    private async ValueTask IncreaseScoresAsync()
    {
        if (this._siege.OwnerGuildId is not { } owner)
        {
            return;
        }

        var server = (this._gameContext as IGameServerContext)?.GuildServer;
        foreach (var guild in this._siege.Guilds.Where(x => x.Side == CastleSiegeJoinSide.Defense).Select(x => x.GuildId).ToHashSet())
        {
            var score = guild == owner ? this.Settings.GuildScoreCastleSiege : this.Settings.GuildScoreCastleSiegeMembers;
            if (score <= 0)
            {
                continue;
            }

            if (server is not null && await server.GetGuildIdAsync(guild).ConfigureAwait(false) is not 0 and var id)
            {
                await server.IncreaseGuildScoreAsync(id, score).ConfigureAwait(false);
                continue;
            }

            using var storage = this._gameContext.PersistenceContextProvider.CreateNewGuildContext();
            if (await storage.GetByIdAsync<Guild>(guild).ConfigureAwait(false) is { } stored)
            {
                stored.Score += score;
                await storage.SaveChangesAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Stores a reward for everybody who has fought long enough, whether the side has won or not.</summary>
    /// <returns>The characters.</returns>
    private async ValueTask<IReadOnlyCollection<Guid>> StoreRewardsAsync()
    {
        var shortest = TimeSpan.FromSeconds(this.Settings.ParticipantRewardMinSeconds);
        var characters = this._presence.Where(x => x.Value >= shortest).Select(x => x.Key).ToHashSet();
        if (this.Settings.RewardItemDefinition is not { } reward || characters.Count == 0)
        {
            return [];
        }

        if (!reward.IsActive)
        {
            this._gameContext.LoggerFactory.CreateLogger<CastleSiegeBattle>().LogWarning(
                "Castle siege reward item {ItemId} ({Group}:{Number}) is switched off and was excluded.",
                reward.GetId(),
                reward.Group,
                reward.Number);
            return [];
        }

        // First they are stored for all. So nobody loses anything if the server stops now.
        await this._siege.StoreRewardsAsync(characters, reward).ConfigureAwait(false);
        return characters;
    }

    private async ValueTask GiveRewardsAsync(IReadOnlyCollection<Guid> characters)
    {
        if (characters.Count == 0)
        {
            return;
        }

        foreach (var player in await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter is { } character && characters.Contains(character.Id))
            {
                await player.RunLoggedAsync(() => player.RunPersistenceExclusiveAsync(() => PlugIns.CastleSiegePendingRewardPlugIn.GiveAsync(player))).ConfigureAwait(false);
            }
        }
    }

    /// <summary>A player on the map.</summary>
    /// <param name="Side">The side.</param>
    /// <param name="Member">The guild.</param>
    /// <param name="CharacterId">The character.</param>
    /// <param name="Seen">When it was looked at.</param>
    private sealed record Fighter(CastleSiegeJoinSide Side, CastleSiegeMember? Member, Guid? CharacterId, DateTime Seen);
}
