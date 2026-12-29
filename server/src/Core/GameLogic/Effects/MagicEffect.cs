// <copyright file="MagicEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>
/// A magic effect of somebody, such as a blessing or ice. Each one is used once.
/// </summary>
/// <param name="definition">The kind of effect.</param>
/// <param name="duration">How long it lasts; <see cref="Timeout.InfiniteTimeSpan"/> if it has no end.</param>
/// <param name="powerUps">What it does to attributes.</param>
public class MagicEffect(MagicEffectDefinition definition, TimeSpan duration, IReadOnlyList<EffectPowerUp> powerUps)
{
    /// <summary>Gets the number of the kind.</summary>
    public short Id => this.Definition.Number;

    /// <summary>Gets the kind of effect.</summary>
    public MagicEffectDefinition Definition { get; } = definition;

    /// <summary>Gets how long it lasts.</summary>
    public TimeSpan Duration { get; } = duration;

    /// <summary>Gets a value indicating whether it ends by itself.</summary>
    public bool HasEnd => this.Duration != Timeout.InfiniteTimeSpan;

    /// <summary>Gets or sets a value indicating whether it goes on after the player has left and come back.</summary>
    public bool KeepsAcrossLogout { get; set; }

    /// <summary>Gets or sets a value indicating whether this effect originated from a purchased cash-shop boost.</summary>
    public bool IsPurchased { get; set; }

    /// <summary>Gets or sets the UTC expiration timestamp of this effect, when timed.</summary>
    public DateTime? ExpiresAtUtc { get; set; }

    /// <summary>Gets what it does to attributes.</summary>
    public IReadOnlyList<EffectPowerUp> PowerUps { get; } = powerUps;

    /// <summary>Does what the effect does again and again, such as hurting. By default nothing.</summary>
    /// <param name="cancellationToken">Ends the work if the effect ends before its time. At the end of its time, it isn't cancelled.</param>
    /// <returns>A task which ends with the work.</returns>
    protected internal virtual Task WorkAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
