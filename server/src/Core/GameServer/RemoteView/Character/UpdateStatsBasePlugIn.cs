// <copyright file="UpdateStatsBasePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;

/// <summary>Shows health, mana and other values which often change. Changes within a short time come together.</summary>
public abstract class UpdateStatsBasePlugIn : IUpdateStatsPlugIn, IDisposable
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(16);
    private static readonly HashSet<AttributeDefinition> CurrentStats = [Stats.CurrentHealth, Stats.CurrentShield, Stats.CurrentMana, Stats.CurrentAbility];
    private static readonly HashSet<AttributeDefinition> MaximumStats = [Stats.MaximumHealth, Stats.MaximumShield, Stats.MaximumMana, Stats.MaximumAbility];
    private static readonly HashSet<AttributeDefinition> Speeds = [Stats.AttackSpeed, Stats.MagicSpeed];

    private readonly DelayedUpdate _current;
    private readonly DelayedUpdate _maximum;
    private readonly bool _isShowingSpeeds;

    /// <summary>Initializes a new instance of the <see cref="UpdateStatsBasePlugIn"/> class.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isShowingSpeeds">If <c>true</c>, the packet of the current values also contains the speeds.</param>
    protected UpdateStatsBasePlugIn(RemotePlayer player, bool isShowingSpeeds)
    {
        var clock = player.GameContext.Clock;
        this.Player = player;
        this._isShowingSpeeds = isShowingSpeeds;
        this._current = new(clock, MinimumInterval, () => this.ShowAsync(this.UpdateCurrentStatsAsync), player.Logger);
        this._maximum = new(clock, MinimumInterval, () => this.ShowAsync(this.UpdateMaximumStatsAsync), player.Logger);
    }

    /// <summary>Gets the player.</summary>
    protected RemotePlayer Player { get; }

    /// <inheritdoc />
    public ValueTask UpdateStatsAsync(AttributeDefinition attribute, float value)
    {
        if (CurrentStats.Contains(attribute) || (this._isShowingSpeeds && Speeds.Contains(attribute)))
        {
            this._current.Request();
        }
        else if (MaximumStats.Contains(attribute))
        {
            this._maximum.Request();
        }

        return default;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Shows the current values.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <returns>A task which ends when the packets are on their way.</returns>
    protected abstract ValueTask UpdateCurrentStatsAsync(IAttributeSystem attributes);

    /// <summary>Shows the greatest possible values.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <returns>A task which ends when the packets are on their way.</returns>
    protected abstract ValueTask UpdateMaximumStatsAsync(IAttributeSystem attributes);

    /// <summary>Ends all updates.</summary>
    /// <param name="disposing">If <c>true</c>, it's called by <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._current.Dispose();
            this._maximum.Dispose();
        }
    }

    private ValueTask ShowAsync(Func<IAttributeSystem, ValueTask> update)
        => this.Player is { Connection.Connected: true, Attributes: { } attributes } && this.Player.PlayerState.CurrentState == PlayerState.EnteredWorld
            ? update(attributes)
            : default;
}
