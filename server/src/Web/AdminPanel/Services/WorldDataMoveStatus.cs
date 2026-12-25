// <copyright file="WorldDataMoveStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Text.Json;

/// <summary>What the launcher says about moving the Season 6.3 data into its own database.</summary>
/// <param name="IsRunning">Whether the data is being moved; otherwise the last try didn't work.</param>
/// <param name="Percent">How much is done.</param>
/// <param name="CanTryAgain">Whether HNMO waits for the host's "Try again".</param>
/// <param name="TextEn">The text in English.</param>
/// <param name="TextVi">The text in Vietnamese.</param>
internal sealed record WorldDataMoveStatus(bool IsRunning, int Percent, bool CanTryAgain, string TextEn, string TextVi)
{
    /// <summary>Reads it from the answer of the launcher's <c>/api/control/status</c>.</summary>
    /// <param name="status">The answer.</param>
    /// <returns>The status, or <c>null</c> when there's nothing to show.</returns>
    internal static WorldDataMoveStatus? Read(JsonElement status)
    {
        if (!status.TryGetProperty("worldDataMove", out var move) || move.ValueKind != JsonValueKind.Object
            || !move.TryGetProperty("textEn", out var en) || en.GetString() is not { Length: > 0 } textEn)
        {
            return null;
        }

        return new WorldDataMoveStatus(
            move.TryGetProperty("state", out var state) && state.GetString() == "moving",
            move.TryGetProperty("percent", out var percent) && percent.TryGetInt32(out var value) ? Math.Clamp(value, 0, 100) : 0,
            move.TryGetProperty("canTryAgain", out var again) && again.ValueKind == JsonValueKind.True,
            textEn,
            move.TryGetProperty("textVi", out var vi) && vi.GetString() is { Length: > 0 } textVi ? textVi : textEn);
    }
}
