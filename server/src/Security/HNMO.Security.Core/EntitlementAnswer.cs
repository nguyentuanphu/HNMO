// <copyright file="EntitlementAnswer.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>The limits in force and why.</summary>
/// <param name="Reason">Why these are the limits.</param>
/// <param name="MaximumPlayers">The players who may be in the game at once.</param>
/// <param name="Folders">The HNMO folders which may run at once on this computer.</param>
/// <param name="HasPaidPlan">Whether the licence, in force or not, carries more than the free server has.</param>
public sealed record EntitlementAnswer(EntitlementReason Reason, int MaximumPlayers, int Folders, bool HasPaidPlan)
{
    /// <summary>Gets a value indicating whether the licence is in force.</summary>
    public bool IsLicensed => this.Reason == EntitlementReason.Licensed;

    /// <summary>The free server: always playable, whatever the reason.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="hasPaidPlan">Whether there is a paid plan which isn't in force.</param>
    /// <returns>The limits of the free server.</returns>
    public static EntitlementAnswer Free(EntitlementReason reason, bool hasPaidPlan = false)
        => new(reason, SecurityLicenseParser.DefaultMaximumPlayers, SecurityLicenseParser.DefaultFolders, hasPaidPlan);

    /// <summary>The stricter one of two answers.</summary>
    /// <param name="other">The other answer.</param>
    /// <returns>The lower limits, with the reason of the answer which lowers them.</returns>
    public EntitlementAnswer Strictest(EntitlementAnswer other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var lower = other.MaximumPlayers < this.MaximumPlayers || (this.IsLicensed && !other.IsLicensed) ? other : this;
        return lower with
        {
            MaximumPlayers = Math.Min(this.MaximumPlayers, other.MaximumPlayers),
            Folders = Math.Min(this.Folders, other.Folders),
            HasPaidPlan = this.HasPaidPlan || other.HasPaidPlan,
        };
    }
}
