// <copyright file="CustomModuleValidationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Outcome of validating and hot-reloading a signed custom module envelope.</summary>
public sealed record CustomModuleValidationResult
{
    /// <summary>Gets a value indicating whether validation and atomic swap succeeded.</summary>
    public bool IsValid { get; init; }

    /// <summary>Gets the machine-readable rejection code, if invalid.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>Gets the English failure reason, if invalid.</summary>
    public string? ReasonEn { get; init; }

    /// <summary>Gets the Vietnamese failure reason, if invalid.</summary>
    public string? ReasonVi { get; init; }

    /// <summary>Gets the active snapshot after the operation (previous snapshot if preserved, or <see cref="CustomModuleSnapshot.Empty"/>).</summary>
    public CustomModuleSnapshot Snapshot { get; init; } = CustomModuleSnapshot.Empty;

    /// <summary>Gets a value indicating whether a previous valid snapshot was preserved on reload failure.</summary>
    public bool PreservedPrevious { get; init; }
}
