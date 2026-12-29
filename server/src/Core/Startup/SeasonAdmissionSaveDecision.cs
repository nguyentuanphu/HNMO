// <copyright file="SeasonAdmissionSaveDecision.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

/// <summary>Outcome of validating a season visibility/enabled configuration save.</summary>
/// <param name="IsAllowed">Whether the save may proceed.</param>
/// <param name="ErrorCode">Stable error code when refused, or <c>null</c> when allowed.</param>
/// <param name="Message">Bilingual (EN+VI) explanation when refused, or <c>null</c> when allowed.</param>
public sealed record SeasonAdmissionSaveDecision(bool IsAllowed, string? ErrorCode = null, string? Message = null)
{
    /// <summary>Gets a shared allowed decision.</summary>
    public static SeasonAdmissionSaveDecision Allowed { get; } = new(true);
}
