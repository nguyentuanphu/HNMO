// <copyright file="SoccerBall.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>A ball. A hit doesn't hurt it, but moves it away from the attacker.</summary>
public sealed class SoccerBall : AttackableNpcBase
{
    private const int KickDistance = 2;
    private const int SkillDistance = 3;

    /// <summary>Initializes a new instance of the <see cref="SoccerBall"/> class.</summary>
    /// <param name="spawnArea">Where it lies at the beginning, and after each goal.</param>
    /// <param name="definition">The definition.</param>
    /// <param name="map">The map.</param>
    /// <param name="clock">The clock.</param>
    public SoccerBall(MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, IClock? clock = null)
        : base(spawnArea, definition, map, clock)
    {
        // Without a list which works, no poison and nothing else has an effect on it.
        this.MagicEffectList.Dispose();
    }

    /// <summary>Gets what happens at a goal, with the team which gets the points.</summary>
    internal Action<GuildWarTeam>? OnGoal { get; init; }

    /// <summary>Gets the ground with its goals.</summary>
    internal BattleZoneDefinition? BattleZone { get; init; }

    /// <summary>Moves the ball.</summary>
    /// <param name="hit">The hit. A skill moves it further.</param>
    /// <param name="attacker">The attacker.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: that everybody can move it, not only those who play, that it's shown like a push, and that it rolls no further
    /// than the first tile of a goal.
    /// </remarks>
    public override async ValueTask TakeHitAsync(HitResult hit, ICombatant attacker)
    {
        if ((attacker as ILocateable ?? attacker.Owner as ILocateable) is not { } kicker || kicker.CurrentMap != this.CurrentMap)
        {
            return;
        }

        var changes = new List<AreaChange?>();
        GuildWarTeam? scorer = null;

        // Under the gate, two kicks at the same time come one after the other, and a goal counts once.
        lock (MapPresence.Of(this).Gate)
        {
            var direction = kicker.Position == this.Position ? (kicker as IRotatable)?.Rotation ?? Direction.Undefined : kicker.Position.GetDirectionTo(this.Position);
            if (!this.IsAlive || direction == Direction.Undefined)
            {
                return;
            }

            var target = this.Position;
            for (var i = hit.IsFromSkill ? SkillDistance : KickDistance; i > 0 && scorer is null && this.GetNext(target, direction) is { } next; i--)
            {
                scorer = this.GetScorer(target, next);
                target = next;
            }

            if (target == this.Position)
            {
                return;
            }

            this.Rotation = direction;
            changes.Add(this.CurrentMap.QueueMove(this, target, MoveType.Instant, MoveNotice.Everybody));
            if (scorer is not null)
            {
                changes.Add(this.CurrentMap.QueueMove(this, new(this.SpawnArea.X1, this.SpawnArea.Y1), MoveType.Instant, MoveNotice.Everybody));
            }
        }

        foreach (var change in changes)
        {
            await GameMap.ShowAsync(change).ConfigureAwait(false);
        }

        if (scorer is { } team)
        {
            this.OnGoal?.Invoke(team);
        }
    }

    private static bool Contains(Rectangle? area, Point point)
        => area is not null && point.X >= area.X1 && point.X <= area.X2 && point.Y >= area.Y1 && point.Y <= area.Y2;

    private Point? GetNext(Point from, Direction direction)
    {
        var (stepX, stepY) = SkillPush.GetStep(direction);
        var (x, y) = (from.X + stepX, from.Y + stepY);
        return x is >= byte.MinValue and <= byte.MaxValue && y is >= byte.MinValue and <= byte.MaxValue && this.CurrentMap.Terrain.AIgrid[x, y] == 1
            ? new((byte)x, (byte)y)
            : null;
    }

    /// <summary>Gets the team which gets the points, if the ball comes from outside into a goal.</summary>
    private GuildWarTeam? GetScorer(Point from, Point to)
    {
        if (Contains(this.BattleZone?.LeftGoal, to) && !Contains(this.BattleZone?.LeftGoal, from))
        {
            return GuildWarTeam.Second;
        }

        return Contains(this.BattleZone?.RightGoal, to) && !Contains(this.BattleZone?.RightGoal, from) ? GuildWarTeam.First : null;
    }
}
