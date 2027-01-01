// <copyright file="LiveEventViewResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Text.Json.Serialization;

/// <summary>Response envelope returned by <see cref="LiveEventViewService.Query"/>.</summary>
/// <param name="Status">HTTP status code (200, 401, 403, 429, or 503).</param>
/// <param name="Enabled">Whether the view is enabled for the active season.</param>
/// <param name="ActiveViewers">Current count of active sliding viewer leases.</param>
/// <param name="MaxViewers">Configured viewer cap (clamped 1–500).</param>
/// <param name="Events">Event snapshots (empty on probe or error).</param>
/// <param name="Error">Optional error code.</param>
public sealed record LiveEventViewResult(
    int Status,
    bool Enabled,
    int ActiveViewers,
    int MaxViewers,
    IReadOnlyList<LiveEventSnapshot> Events,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error = null);
