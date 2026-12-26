// <copyright file="WorldDataMoveStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Text.Json;

/// <summary>The status of moving Season 6.3's world data into its own database, as the Seasons page shows it.</summary>
/// <param name="IsRunning">Whether the move is running now.</param>
/// <param name="IsDone">Whether the move of this server finished cleanly.</param>
/// <param name="Percent">The progress in percent, 0 to 100.</param>
/// <param name="CanTryAgain">Whether the host may press "Try again".</param>
/// <param name="TextEn">What happened, in English.</param>
/// <param name="TextVi">What happened, in Vietnamese.</param>
internal sealed record WorldDataMoveStatus(bool IsRunning, bool IsDone, int Percent, bool CanTryAgain, string TextEn, string TextVi)
{
    /// <summary>Default English completion message shown once after Season 6.3's data move succeeds.</summary>
    internal const string DoneTextEn = "The Season 6.3 data now has its own database. Nothing was lost; the old copy is kept.";

    /// <summary>Default Vietnamese completion message shown once after Season 6.3's data move succeeds.</summary>
    internal const string DoneTextVi = "Dữ liệu Season 6.3 đã có cơ sở dữ liệu riêng. Không mất gì; bản cũ vẫn được giữ.";

    /// <summary>Reads it from the answer of the launcher's <c>/api/control/status</c>.</summary>
    /// <param name="status">The answer.</param>
    /// <returns>The status, or <c>null</c> when there's nothing to show.</returns>
    internal static WorldDataMoveStatus? Read(JsonElement status)
    {
        if (!status.TryGetProperty("worldDataMove", out var move) || move.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var stateText = move.TryGetProperty("state", out var state) ? state.GetString() : null;
        var isDone = string.Equals(stateText, "done", StringComparison.OrdinalIgnoreCase);

        var textEn = move.TryGetProperty("textEn", out var en) ? en.GetString() : null;
        if (string.IsNullOrEmpty(textEn))
        {
            if (!isDone)
            {
                return null;
            }

            textEn = DoneTextEn;
        }

        var textVi = move.TryGetProperty("textVi", out var vi) && vi.GetString() is { Length: > 0 } v
            ? v
            : (isDone ? DoneTextVi : textEn);

        return new WorldDataMoveStatus(
            string.Equals(stateText, "moving", StringComparison.OrdinalIgnoreCase),
            isDone,
            move.TryGetProperty("percent", out var percent) && percent.TryGetInt32(out var value) ? Math.Clamp(value, 0, 100) : 0,
            move.TryGetProperty("canTryAgain", out var again) && again.ValueKind == JsonValueKind.True,
            textEn,
            textVi);
    }
}
