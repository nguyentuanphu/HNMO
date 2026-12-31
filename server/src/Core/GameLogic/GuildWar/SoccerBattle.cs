// <copyright file="SoccerBattle.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GuildWar;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>What happens on the ground during a soccer match.</summary>
internal sealed class SoccerBattle
{
    private readonly SoccerGameMap _field;
    private readonly Rectangle _ground;
    private readonly SoccerBall _ball;
    private volatile bool _hasEnded;

    private SoccerBattle(SoccerGameMap field, Rectangle ground, MonsterDefinition ball, IClock clock, Action<GuildWarTeam> onGoal)
    {
        this._field = field;
        this._ground = ground;
        var (x, y) = ((byte)((ground.X1 + ground.X2) / 2), (byte)((ground.Y1 + ground.Y2) / 2));
        var place = new MonsterSpawnArea { MonsterDefinition = ball, GameMap = field.Definition, X1 = x, X2 = x, Y1 = y, Y2 = y, Quantity = 1 };
        this._ball = new(place, ball, field, clock) { BattleZone = field.BattleZone, OnGoal = onGoal };
    }

    /// <summary>Finds the map with the ground.</summary>
    /// <param name="context">The game.</param>
    /// <returns>The map; <c>null</c> if this server has none.</returns>
    public static async ValueTask<SoccerGameMap?> FindFieldAsync(IGameContext context)
        => context.Configuration.Maps.Where(x => x.BattleZone is { Type: BattleType.Soccer, Ground: not null }).MinBy(x => x.Number) is { } definition
            ? await context.GetMapAsync(definition).ConfigureAwait(false) as SoccerGameMap
            : null;

    /// <summary>Takes the ground for a match.</summary>
    /// <param name="field">The map.</param>
    /// <param name="context">The game.</param>
    /// <param name="onGoal">What happens at a goal, with the team which gets the points.</param>
    /// <returns>The match; <c>null</c> if two other guilds are playing, or if there is no ball.</returns>
    public static SoccerBattle? TryBegin(SoccerGameMap field, IGameContext context, Action<GuildWarTeam> onGoal)
    {
        if (field.BattleZone.Ground is not { } ground || context.Configuration.Monsters.FirstOrDefault(x => x.ObjectKind == NpcObjectKind.SoccerBall) is not { } ball)
        {
            field.Logger.LogWarning("There is no soccer ball for the map {Map}.", field.Definition.Number);
            return null;
        }

        var result = new SoccerBattle(field, ground, ball, context.Clock, onGoal);
        if (field.TryBegin(result))
        {
            return result;
        }

        result._ball.Dispose();
        return null;
    }

    /// <summary>Puts the ball in the center.</summary>
    /// <returns>The task.</returns>
    public async ValueTask AddBallAsync()
    {
        await this._ball.SpawnAsync().ConfigureAwait(false);
        if (this._hasEnded)
        {
            await this.RemoveBallAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Ends the match, so that others can play.</summary>
    /// <returns>The task which takes the ball away.</returns>
    public Func<ValueTask> End()
    {
        this._hasEnded = true;
        this._field.End(this);
        return this.RemoveBallAsync;
    }

    /// <summary>Brings a player to the place where the team begins.</summary>
    /// <param name="player">The player.</param>
    /// <param name="team">The team.</param>
    /// <remarks>Unconfirmed: the first team is the left one, because its goal is the left one. Whoever trades just then doesn't come.</remarks>
    public void Bring(Player player, GuildWarTeam team)
    {
        var zone = this._field.BattleZone;
        var (x, y) = team == GuildWarTeam.First ? (zone.LeftTeamSpawnPointX, zone.LeftTeamSpawnPointY) : (zone.RightTeamSpawnPointX, zone.RightTeamSpawnPointY);
        var gate = x is { } known ? new ExitGate { Map = this._field.Definition, X1 = known, X2 = known, Y1 = y, Y2 = y } : this.GetReturnGate();
        player.RunInBackground(async () => await player.WarpToAsync(gate).ConfigureAwait(false));
    }

    /// <summary>Brings a player who doesn't play any more away from the ground.</summary>
    /// <param name="player">The player.</param>
    public void SendAway(Player player) => player.RunInBackground(async () =>
    {
        if (player.CurrentMap == this._field && this._field.Definition.ExitGates.Where(x => x.IsSpawnGate).ToList().SelectRandom(player.Random) is { } gate)
        {
            await player.WarpToAsync(gate).ConfigureAwait(false);
        }
    });

    /// <summary>Gets the place at which those who have died come back.</summary>
    /// <returns>The whole ground.</returns>
    public ExitGate GetReturnGate() => new() { Map = this._field.Definition, X1 = this._ground.X1, X2 = this._ground.X2, Y1 = this._ground.Y1, Y2 = this._ground.Y2 };

    /// <summary>Determines whether any remaining participant is still on or warping onto the soccer field.</summary>
    /// <param name="participants">The remaining match participants.</param>
    /// <returns><c>true</c> if at least one participant is still on the field or mid-warp to it.</returns>
    public bool HasAnyPlayerOnField(IEnumerable<Player> participants)
        => participants.Any(p => p.CurrentMap == this._field || p.PlayerState.CurrentState == PlayerState.ChangingMap);

    private async ValueTask RemoveBallAsync()
    {
        await this._field.RemoveAsync(this._ball).ConfigureAwait(false);
        this._ball.Dispose();
    }
}
