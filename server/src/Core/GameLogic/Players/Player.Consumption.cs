// <copyright file="Player.Consumption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>The part of a player which has to do with the use of items.</summary>
public partial class Player
{
    /// <summary>Gets or sets until when the player can't use another potion.</summary>
    public DateTime PotionCooldownUntil { get; set; }

    /// <summary>Gets the random source.</summary>
    internal IRandomizer Random => this._random;

    /// <summary>Goes to the safe zone which belongs to the current map.</summary>
    /// <returns><c>false</c> if that's not possible now, or if there is none.</returns>
    public async ValueTask<bool> WarpToSafezoneAsync()
    {
        var map = this.CurrentMap?.Definition;
        return (map?.SafezoneMap ?? map)?.ExitGates.Where(x => x.IsSpawnGate).ToList().SelectRandom(this._random) is { } gate
            && await this.WarpToAsync(gate).ConfigureAwait(false);
    }

    /// <summary>Goes to the map where the characters of this class begin.</summary>
    /// <returns><c>false</c> if that's not possible now, or if there is none.</returns>
    internal async ValueTask<bool> WarpHomeAsync()
        => this.SelectedCharacter?.CharacterClass?.HomeMap?.ExitGates.Where(x => x.IsSpawnGate).ToList().SelectRandom(this._random) is { } gate
            && await this.WarpToAsync(gate).ConfigureAwait(false);

    /// <summary>Begins the time in which the player can't use another potion.</summary>
    /// <param name="time">The time.</param>
    /// <returns><c>false</c> if the time after the last potion isn't over.</returns>
    internal bool TryStartPotionCooldown(TimeSpan time)
    {
        var now = this.GameContext.Clock.UtcNow;
        if (this.PotionCooldownUntil > now)
        {
            return false;
        }

        this.PotionCooldownUntil = now + time;
        return true;
    }

    /// <summary>Lets a value recover by a potion. It goes on by itself until the player dies or leaves.</summary>
    /// <param name="current">The value.</param>
    /// <param name="maximum">Its maximum.</param>
    /// <param name="settings">The settings of the potion.</param>
    /// <param name="potionLevel">The level of the potion.</param>
    internal void StartRecovery(AttributeDefinition current, AttributeDefinition maximum, RecoverConsumeHandlerConfiguration settings, int potionLevel)
    {
        if (this._loaded is not { } loaded)
        {
            return;
        }

        var steps = Potions.GetSteps(settings, loaded.Attributes[maximum], potionLevel, (int)loaded.Attributes[Stats.Level]);
        _ = BackgroundWork.StartAsync(() => this.RunLoggedAsync(async () =>
        {
            foreach (var (delay, amount) in steps)
            {
                if (delay > TimeSpan.Zero)
                {
                    await this.GameContext.Clock.Delay(delay).ConfigureAwait(false);
                }

                if (this._loaded != loaded || !loaded.Fight.Recover(current, maximum, amount))
                {
                    return;
                }
            }
        }));
    }

    /// <summary>Makes an effect which the player gives to itself.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <returns>The effect; <c>null</c> if it wouldn't last.</returns>
    internal MagicEffect? CreateOwnEffect(MagicEffectDefinition definition) => this._loaded?.Attack.CreateOwnEffect(definition);

    /// <summary>Makes an effect which the player has for a given time.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <param name="duration">How long it lasts.</param>
    /// <returns>The effect; <c>null</c> without a character in the world, or if there can't be one without a hit.</returns>
    internal MagicEffect? CreateOwnEffect(MagicEffectDefinition definition, TimeSpan duration) => this._loaded?.Attack.CreateOwnEffect(definition, duration);
}
