// <copyright file="EquipmentInspectResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EquipmentInspect;

/// <summary>Result of a read-only character equipment inspect request.</summary>
public sealed record EquipmentInspectResult
{
    /// <summary>Gets the outcome status.</summary>
    public required EquipmentInspectStatus Status { get; init; }

    /// <summary>Gets the canonical snake-case status code.</summary>
    public string StatusCode => ToStatusCode(this.Status);

    /// <summary>Gets the target character summary, or <c>null</c> for non-<see cref="EquipmentInspectStatus.Ok"/> responses.</summary>
    public InspectedCharacterSummary? Target { get; init; }

    /// <summary>Gets the equipped item snapshots (<c>0..11</c>); always empty for non-<see cref="EquipmentInspectStatus.Ok"/> responses.</summary>
    public IReadOnlyList<InspectedEquipmentSlot> Slots { get; init; } = [];

    /// <summary>Gets a value indicating whether post-0.97d fields were stripped for Classic 0.97d rules.</summary>
    public bool ClassicStripped { get; init; }

    /// <summary>Gets the remaining cooldown in milliseconds when <see cref="Status"/> is <see cref="EquipmentInspectStatus.RateLimited"/>.</summary>
    public int RetryAfterMilliseconds { get; init; }

    /// <summary>Maps an <see cref="EquipmentInspectStatus"/> to its canonical wire status string.</summary>
    /// <param name="status">The status value.</param>
    /// <returns>The snake-case status code.</returns>
    public static string ToStatusCode(EquipmentInspectStatus status) => status switch
    {
        EquipmentInspectStatus.Ok => "ok",
        EquipmentInspectStatus.HiddenByPlayer => "hidden_by_player",
        EquipmentInspectStatus.OutOfRange => "out_of_range",
        EquipmentInspectStatus.DifferentMap => "different_map",
        EquipmentInspectStatus.TargetNotFound => "target_not_found",
        EquipmentInspectStatus.RateLimited => "rate_limited",
        EquipmentInspectStatus.InvalidViewer => "invalid_viewer",
        _ => "target_not_found",
    };

    /// <summary>Creates an empty non-success result with zero item or target data.</summary>
    /// <param name="status">The failure or refusal status.</param>
    /// <param name="retryAfterMilliseconds">Optional remaining rate-limit delay in milliseconds.</param>
    /// <returns>The refusal result.</returns>
    public static EquipmentInspectResult Refused(EquipmentInspectStatus status, int retryAfterMilliseconds = 0) => new()
    {
        Status = status,
        Target = null,
        Slots = [],
        ClassicStripped = false,
        RetryAfterMilliseconds = retryAfterMilliseconds,
    };
}
