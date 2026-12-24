// <copyright file="GateNpc.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Skills;

/// <summary>A gate which a player has opened for a while. It takes the player and the own party to another map.</summary>
/// <remarks>
/// Unconfirmed: whoever comes near it goes through it, without a click; it looks once a second; it stays the whole time, also when
/// the player who opened it is gone; and who may not go to the map isn't told so.
/// </remarks>
public sealed class GateNpc : NonPlayerCharacter, IDisposable
{
    private const int Range = 2;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private readonly IClock _clock;
    private readonly PeriodicWork _work;
    private readonly DateTime _end;

    /// <summary>Initializes a new instance of the <see cref="GateNpc"/> class.</summary>
    /// <param name="spawnArea">Where it stands.</param>
    /// <param name="definition">What it looks like.</param>
    /// <param name="map">The map.</param>
    /// <param name="owner">The player who opens it.</param>
    /// <param name="target">Where it leads.</param>
    /// <param name="duration">How long it stays.</param>
    public GateNpc(MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, Player owner, ExitGate target, TimeSpan duration)
        : base(spawnArea, definition, map)
    {
        this.Owner = owner;
        this.Target = target;
        this._clock = owner.GameContext.Clock;
        this._end = this._clock.UtcNow + duration;
        this._work = new(this._clock, map.Logger, this.GetNextInterval, this.LookAsync);
    }

    /// <summary>Gets the player who has opened it.</summary>
    public Player Owner { get; }

    /// <summary>Gets where it leads.</summary>
    public ExitGate Target { get; }

    /// <inheritdoc />
    public void Dispose() => this._work.Stop();

    /// <summary>Puts it on the map.</summary>
    /// <returns><c>false</c> if there is no room for it.</returns>
    internal async ValueTask<bool> OpenAsync()
    {
        await this.CurrentMap.AddAsync(this).ConfigureAwait(false);
        if (this.CurrentMap.GetObject(this.Id) != this)
        {
            return false;
        }

        this._work.Start();
        return true;
    }

    private TimeSpan GetNextInterval() => this._end - this._clock.UtcNow is var left && left < Interval ? left : Interval;

    private async ValueTask LookAsync()
    {
        if (this._clock.UtcNow >= this._end || !this.Owner.IsAlive || this.Owner.CurrentMap is null)
        {
            this.Dispose();
            await this.CurrentMap.RemoveAsync(this).ConfigureAwait(false);
            return;
        }

        foreach (var player in this.CurrentMap.GetObjects().OfType<Player>().Where(this.CanPass).ToList())
        {
            await player.WarpToAsync(this.Target).ConfigureAwait(false);
        }
    }

    private bool CanPass(Player player)
        => (player == this.Owner || (player.Party is { } party && party == this.Owner.Party))
            && SkillUse.IsNear(player.Position, this.Position, Range)
            && this.Target.Map is { } map
            && player.GameContext.WarpRules.GetRefusal(player, map) is null;
}
