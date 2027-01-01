// <copyright file="PlannedRestartRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Request parameters for a planned host update or restart.</summary>
/// <param name="MinutesUntilRestart">Optional minutes left before restart (<c>0</c> = immediate; <c>null</c> = no notice).</param>
/// <param name="SaveAllPlayers">Whether to save all online players before disconnecting.</param>
/// <param name="Reason">Optional operator reason recorded in the activity log.</param>
public sealed record PlannedRestartRequest(int? MinutesUntilRestart, bool SaveAllPlayers = true, string? Reason = null);
