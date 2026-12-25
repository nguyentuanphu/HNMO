// <copyright file="PoisonMagicEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Timers;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>
/// The magic effect for poison, which will damage the character in an interval until the effect ends.
/// </summary>
public sealed class PoisonMagicEffect : MagicEffect
{
    private readonly Timer _damageTimer;

    /// <summary>
    /// Initializes a new instance of the <see cref="PoisonMagicEffect"/> class.
    /// </summary>
    /// <param name="powerUp">The power up.</param>
    /// <param name="definition">The definition.</param>
    /// <param name="duration">The duration.</param>
    /// <param name="attacker">The attacker.</param>
    /// <param name="owner">The owner.</param>
    public PoisonMagicEffect(IElement powerUp, MagicEffectDefinition definition, TimeSpan duration, IAttacker attacker, IAttackable owner)
        : base(powerUp, definition, duration)
    {
        this.Attacker = attacker;
        this.Owner = owner;
        this._damageTimer = new Timer(3000);
        this._damageTimer.Elapsed += this.OnDamageTimerElapsed;
        this._damageTimer.Start();
    }

    /// <summary>
    /// Gets the owner of the effect.
    /// </summary>
    public IAttackable Owner { get; }

    /// <summary>
    /// Gets the attacker which applied the effect.
    /// </summary>
    public IAttacker Attacker { get; }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            this._damageTimer.Stop();
            this._damageTimer.Dispose();
        }
    }

    /// <summary>
    /// Applies the damage of one tick of the poison, as the damage timer does every 3 seconds; nothing once the effect ended
    /// or the owner died.
    /// </summary>
    /// <returns>The applied damage; 0, if none was applied.</returns>
    internal async ValueTask<uint> ApplyDamageTickAsync()
    {
        if (!this.Owner.IsAlive || this.IsDisposed || this.IsDisposing)
        {
            return 0;
        }

        var damage = this.Owner.Attributes[Stats.CurrentHealth] * this.Attacker.Attributes[Stats.PoisonDamageMultiplier];
        if (damage <= 0)
        {
            return 0;
        }

        await this.Owner.ApplyPoisonDamageAsync(this.Attacker, (uint)damage).ConfigureAwait(false);
        return (uint)damage;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Catching all Exceptions.")]
    private async void OnDamageTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        try
        {
            await this.ApplyDamageTickAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            (this.Owner as ILoggerOwner)?.Logger.LogError(ex, "Error when applying poison damage");
        }
    }
}