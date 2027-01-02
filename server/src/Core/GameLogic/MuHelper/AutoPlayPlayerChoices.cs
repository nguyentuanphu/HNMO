// <copyright file="AutoPlayPlayerChoices.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>Stored per-player Auto Play preference choices.</summary>
public sealed class AutoPlayPlayerChoices
{
    /// <summary>Gets or sets a value indicating whether Auto Play may reset automatically when eligible.</summary>
    public bool AutoReset { get; set; }

    /// <summary>Gets or sets a value indicating whether Auto Play shows a summary when the player comes back.</summary>
    public bool ReturnSummary { get; set; }

    /// <summary>Gets or sets a value indicating whether Auto Play returns to town when the bag is full.</summary>
    public bool ReturnWhenBagFull { get; set; }

    /// <summary>Gets or sets a value indicating whether Auto Play returns to town when out of potions.</summary>
    public bool ReturnWhenOutOfPotions { get; set; }

    /// <summary>Gets or sets a value indicating whether Auto Play sells junk items in town.</summary>
    public bool SellJunk { get; set; }

    /// <summary>Gets or sets the optional stop timer in minutes (0–1440).</summary>
    public int StopAfterMinutes { get; set; }

    /// <summary>Gets or sets a value indicating whether Auto Play alerts on death.</summary>
    public bool AlertOnDeath { get; set; }

    /// <summary>Gets or sets a value indicating whether Auto Play alerts when the bag is full.</summary>
    public bool AlertOnBagFull { get; set; }

    /// <summary>Gets or sets a value indicating whether Auto Play returns to the spot after death.</summary>
    public bool AutoReturnAfterDeath { get; set; }

    /// <summary>
    /// Applies a partial update patch. Any field omitted (<c>null</c>) in <paramref name="patch"/>
    /// keeps the stored value and is never reset.
    /// </summary>
    /// <param name="patch">The incoming partial update request.</param>
    public void ApplyPatch(AutoPlayChoicesPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);

        if (patch.AutoReset is { } autoReset)
        {
            this.AutoReset = autoReset;
        }

        if (patch.ReturnSummary is { } returnSummary)
        {
            this.ReturnSummary = returnSummary;
        }

        if (patch.ReturnWhenBagFull is { } returnWhenBagFull)
        {
            this.ReturnWhenBagFull = returnWhenBagFull;
        }

        if (patch.ReturnWhenOutOfPotions is { } returnWhenOutOfPotions)
        {
            this.ReturnWhenOutOfPotions = returnWhenOutOfPotions;
        }

        if (patch.SellJunk is { } sellJunk)
        {
            this.SellJunk = sellJunk;
        }

        if (patch.StopAfterMinutes is { } stopAfterMinutes)
        {
            this.StopAfterMinutes = Math.Clamp(stopAfterMinutes, 0, 1440);
        }

        if (patch.AlertOnDeath is { } alertOnDeath)
        {
            this.AlertOnDeath = alertOnDeath;
        }

        if (patch.AlertOnBagFull is { } alertOnBagFull)
        {
            this.AlertOnBagFull = alertOnBagFull;
        }

        if (patch.AutoReturnAfterDeath is { } autoReturnAfterDeath)
        {
            this.AutoReturnAfterDeath = autoReturnAfterDeath;
        }
    }

    /// <summary>Builds the response describing current choices and whether the host allows the two extra options.</summary>
    /// <param name="configuration">The host's Auto Play configuration.</param>
    /// <returns>The effective response snapshot.</returns>
    public AutoPlayChoicesResponse ToResponse(MuHelperConfiguration? configuration)
    {
        var enabled = configuration?.Enabled is true;
        var autoResetAllowed = enabled && configuration!.AllowAutoReset;
        var returnSummaryAllowed = enabled && configuration!.AllowReturnSummary;
        return new AutoPlayChoicesResponse(
            this.AutoReset,
            this.ReturnSummary,
            autoResetAllowed,
            returnSummaryAllowed,
            this.ReturnWhenBagFull,
            this.ReturnWhenOutOfPotions,
            this.SellJunk,
            this.StopAfterMinutes,
            this.AlertOnDeath,
            this.AlertOnBagFull,
            this.AutoReturnAfterDeath);
    }

    /// <summary>Creates a deep copy of these choices.</summary>
    /// <returns>A cloned instance.</returns>
    public AutoPlayPlayerChoices Clone() => new()
    {
        AutoReset = this.AutoReset,
        ReturnSummary = this.ReturnSummary,
        ReturnWhenBagFull = this.ReturnWhenBagFull,
        ReturnWhenOutOfPotions = this.ReturnWhenOutOfPotions,
        SellJunk = this.SellJunk,
        StopAfterMinutes = this.StopAfterMinutes,
        AlertOnDeath = this.AlertOnDeath,
        AlertOnBagFull = this.AlertOnBagFull,
        AutoReturnAfterDeath = this.AutoReturnAfterDeath,
    };
}
