// <copyright file="CastleSiegeLifeStone.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>A stone which heals the players of its side as soon as it's built.</summary>
public sealed class CastleSiegeLifeStone : CastleSiegeStructure
{
    /// <summary>The number of steps in which it's built.</summary>
    public const byte BuildSteps = 5;

    /// <summary>The time of one step.</summary>
    public static readonly TimeSpan StepTime = TimeSpan.FromSeconds(12);

    private const int StartHealth = 10_000;
    private readonly CastleSiegeBattle _battle;
    private readonly DateTime _start;

    /// <summary>Initializes a new instance of the <see cref="CastleSiegeLifeStone"/> class.</summary>
    /// <param name="battle">The battle.</param>
    /// <param name="place">Its place.</param>
    /// <param name="definition">What it is.</param>
    /// <param name="map">The map.</param>
    /// <param name="guildId">The guild which has set it up.</param>
    /// <param name="side">The side of the guild.</param>
    internal CastleSiegeLifeStone(CastleSiegeBattle battle, Point place, MonsterDefinition definition, GameMap map, Guid guildId, CastleSiegeJoinSide side)
        : base(battle, CastleSiegeRules.CreateSpawnArea(definition, map.Definition, place, default, StartHealth), definition, map, StartHealth, 0)
    {
        this._battle = battle;
        this._start = battle.Clock.UtcNow;
        this.GuildId = guildId;
        this.Side = side;
    }

    /// <summary>Gets the guild which has set it up.</summary>
    public Guid GuildId { get; }

    /// <inheritdoc />
    public override CastleSiegeJoinSide Side { get; }

    /// <summary>Gets the number of finished steps, up to <see cref="BuildSteps"/>.</summary>
    public byte BuildTime { get; private set; }

    /// <summary>Gets a value indicating whether it's built.</summary>
    public bool IsActive => this.BuildTime >= BuildSteps;

    /// <summary>Gets a value indicating whether it belongs to the side of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if both are on the same side.</returns>
    public bool IsOnSideOf(Player player) => this._battle.GetSide(player) == this.Side;

    /// <summary>Goes on with the building.</summary>
    /// <param name="now">The time.</param>
    /// <returns><c>true</c> if another step is finished.</returns>
    internal bool Build(DateTime now)
    {
        var step = (byte)Math.Clamp((now - this._start) / StepTime, 0, BuildSteps);
        if (step <= this.BuildTime)
        {
            return false;
        }

        this.BuildTime = step;
        return true;
    }
}
