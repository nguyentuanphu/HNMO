// <copyright file="CastleSiegeBattle.Members.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Interfaces;

/// <content>The players on the map: their sides, the time for which they fight, what they see and what they get.</content>
public sealed partial class CastleSiegeBattle
{
    private const int MaximumShownPlayers = 1000;
    private const int FirstEffectNumber = (int)CastleSiegeMagicEffectNumber.Defense - (int)CastleSiegeJoinSide.Defense;
    private static readonly TimeSpan MiniMapInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan EffectTime = TimeSpan.FromDays(1);
    private readonly ConcurrentDictionary<Player, Fighter> _members = new();
    private readonly ConcurrentDictionary<Player, short> _effects = new();
    private readonly Dictionary<Guid, (Guid GuildId, TimeSpan Time)> _presence = [];
    private DateTime _nextMiniMap;

    /// <summary>Gets the side of a player who is on the map.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The side.</returns>
    public CastleSiegeJoinSide GetSide(Player player) => this._members.GetValueOrDefault(player)?.Side ?? CastleSiegeJoinSide.None;

    private static bool IsOfficer(Fighter fighter) => fighter.Member?.Position is GuildPosition.GuildMaster or GuildPosition.AssistantMaster;

    private async ValueTask RefreshMembersAsync(GameMap map)
    {
        var players = map.GetObjects().OfType<Player>().ToHashSet();
        foreach (var player in this._members.Keys.Union(this._effects.Keys).Where(x => !players.Contains(x)))
        {
            this._members.TryRemove(player, out _);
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
        var fighter = new Fighter(member is null ? CastleSiegeJoinSide.None : this._siege.GetSide(member), member);
        var previous = this._members.GetValueOrDefault(player);
        this._members[player] = fighter;
        if (isNew || fighter.Side != (previous?.Side ?? CastleSiegeJoinSide.None))
        {
            player.Show<ICastleSiegeJoinSidePlugIn>(x => x.ShowJoinSideAsync(fighter.Side));
        }

        await this.ChangeEffectAsync(player, this._isRunning ? fighter.Side : CastleSiegeJoinSide.None).ConfigureAwait(false);
    }

    /// <remarks>Unconfirmed: who has the effect of the side, and for how long: everybody on the map, during the battle.</remarks>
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
            var definition = this._gameContext.Configuration.MagicEffects.FirstOrDefault(x => x.Number == wanted);
            var powerUps = definition is null ? null : player.CreateOwnEffect(definition)?.PowerUps;
            var effect = new MagicEffect(definition ?? new() { Number = wanted, InformObservers = true }, EffectTime, powerUps ?? []);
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

    /// <remarks>Unconfirmed: the time of a character is added up, also over a change of its side and after leaving the map.</remarks>
    private void CountPresence(TimeSpan elapsed)
    {
        foreach (var (player, fighter) in this._members)
        {
            if (fighter is { Side: not CastleSiegeJoinSide.None, Member: { } member } && player.SelectedCharacter is { } character)
            {
                this._presence[character.Id] = (member.GuildId, this._presence.GetValueOrDefault(character.Id).Time + CastleSiegeCrown.Limit(elapsed));
            }
        }
    }

    private async ValueTask ShowMiniMapAsync(DateTime now)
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
            .. this._placed.Select(x => x.Npc).OfType<CastleSiegeStructure>().Where(x => x.IsAlive).OrderByDescending(x => x is CastleSiegeGate)
                .Select(x => new CastleSiegeMiniMapNpcInfo(x is CastleSiegeGate, x.Position.X, x.Position.Y)),
        ];
        foreach (var player in await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (await CastleSiegeMember.FindAsync(player).ConfigureAwait(false) is { IsAllianceMaster: true } member && this._siege.GetSide(member) is not CastleSiegeJoinSide.None and var side)
            {
                CastleSiegeMiniMapPlayerInfo[] own = [.. places[side].Take(MaximumShownPlayers)];
                player.Show<ICastleSiegeMiniMapPlugIn>(x => x.ShowPlayerPositionsAsync(own));
                player.Show<ICastleSiegeMiniMapPlugIn>(x => x.ShowNpcPositionsAsync(structures));
            }
        }
    }

    /// <summary>Gives the guilds and the players of the side which has the castle at the end what they get.</summary>
    /// <remarks>
    /// Unconfirmed: the guild of the castle gets the first score and the other guilds of its alliance the second one.
    /// Missing: the score of a guild from which nobody is online, because the guild server doesn't know it then.
    /// </remarks>
    private async ValueTask RewardAsync()
    {
        if (this._siege.OwnerGuildId is not { } owner)
        {
            return;
        }

        var winners = this._siege.Guilds.Where(x => x.Side == CastleSiegeJoinSide.Defense).Select(x => x.GuildId).ToHashSet();
        if (this._gameContext is IGameServerContext { GuildServer: { } guilds })
        {
            foreach (var guild in winners)
            {
                var score = guild == owner ? this.Settings.GuildScoreCastleSiege : this.Settings.GuildScoreCastleSiegeMembers;
                if (score > 0 && await guilds.GetGuildIdAsync(guild).ConfigureAwait(false) is not 0 and var id)
                {
                    await guilds.IncreaseGuildScoreAsync(id, score).ConfigureAwait(false);
                }
            }
        }

        var shortest = TimeSpan.FromSeconds(this.Settings.ParticipantRewardMinSeconds);
        var characters = this._presence.Where(x => x.Value.Time >= shortest && winners.Contains(x.Value.GuildId)).Select(x => x.Key).ToHashSet();
        if (this.Settings.RewardItemDefinition is not { } reward || characters.Count == 0)
        {
            return;
        }

        // First they are stored for all. So nobody loses anything if the server stops now.
        await this._siege.StoreRewardsAsync(characters, reward).ConfigureAwait(false);
        foreach (var player in await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter is { } character && characters.Contains(character.Id))
            {
                await player.RunLoggedAsync(() => player.RunPersistenceExclusiveAsync(() => PlugIns.CastleSiegePendingRewardPlugIn.GiveAsync(player))).ConfigureAwait(false);
            }
        }
    }

    private sealed record Fighter(CastleSiegeJoinSide Side, CastleSiegeMember? Member);
}
