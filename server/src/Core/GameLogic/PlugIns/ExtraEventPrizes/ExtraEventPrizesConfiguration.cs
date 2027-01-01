// <copyright file="ExtraEventPrizesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ExtraEventPrizes;

/// <summary>Host-configurable extra prize bundles for core events (all default to disabled / zero bonus).</summary>
public sealed class ExtraEventPrizesConfiguration
{
    /// <summary>Gets or sets a value indicating whether extra event prizes are enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets who receives extra prizes when an event ends (defaults to all finishers).</summary>
    public ExtraEventRecipientMode RecipientMode { get; set; } = ExtraEventRecipientMode.AllFinishers;

    /// <summary>Gets or sets the extra prize bundle for Blood Castle.</summary>
    public HnmoRewardConfig BloodCastle { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Devil Square.</summary>
    public HnmoRewardConfig DevilSquare { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Chaos Castle.</summary>
    public HnmoRewardConfig ChaosCastle { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Kanturu.</summary>
    public HnmoRewardConfig Kanturu { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Crywolf.</summary>
    public HnmoRewardConfig Crywolf { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for invasions.</summary>
    public HnmoRewardConfig Invasion { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Castle Siege.</summary>
    public HnmoRewardConfig CastleSiege { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Raklion.</summary>
    public HnmoRewardConfig Raklion { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Doppelganger.</summary>
    public HnmoRewardConfig Doppelganger { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Imperial Guardian.</summary>
    public HnmoRewardConfig ImperialGuardian { get; set; } = new();

    /// <summary>Gets or sets the extra prize bundle for Illusion Temple.</summary>
    public HnmoRewardConfig IllusionTemple { get; set; } = new();

    /// <summary>Gets the configured reward bundle for <paramref name="kind"/>, or <c>null</c> if disabled or empty.</summary>
    /// <param name="kind">The event category.</param>
    /// <returns>The non-empty reward bundle, or <c>null</c>.</returns>
    public HnmoRewardConfig? GetPrize(ExtraEventPrizeKind kind)
    {
        if (!this.Enabled)
        {
            return null;
        }

        var bundle = kind switch
        {
            ExtraEventPrizeKind.BloodCastle => this.BloodCastle,
            ExtraEventPrizeKind.DevilSquare => this.DevilSquare,
            ExtraEventPrizeKind.ChaosCastle => this.ChaosCastle,
            ExtraEventPrizeKind.Kanturu => this.Kanturu,
            ExtraEventPrizeKind.Crywolf => this.Crywolf,
            ExtraEventPrizeKind.Invasion => this.Invasion,
            ExtraEventPrizeKind.CastleSiege => this.CastleSiege,
            ExtraEventPrizeKind.Raklion => this.Raklion,
            ExtraEventPrizeKind.Doppelganger => this.Doppelganger,
            ExtraEventPrizeKind.ImperialGuardian => this.ImperialGuardian,
            ExtraEventPrizeKind.IllusionTemple => this.IllusionTemple,
            _ => null,
        };

        return bundle is not null && (bundle.Zen > 0 || bundle.Coins > 0 || bundle.Items.Count > 0)
            ? bundle
            : null;
    }
}
