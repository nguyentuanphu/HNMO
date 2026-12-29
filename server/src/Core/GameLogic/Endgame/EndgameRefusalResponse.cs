// <copyright file="EndgameRefusalResponse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

/// <summary>Safe disabled or Classic-unsupported response payload with non-null empty collections.</summary>
/// <param name="Enabled">Always <c>false</c> for refusal responses.</param>
/// <param name="Ok">Always <c>false</c> for refusal responses.</param>
/// <param name="System">The lowercase system key.</param>
/// <param name="Code">The machine-readable refusal code.</param>
/// <param name="Message">The localized EN/VI refusal message.</param>
/// <param name="Items">Non-null empty item collection.</param>
/// <param name="Entries">Non-null empty entry collection.</param>
/// <param name="Unlocked">Non-null empty unlocked collection.</param>
/// <param name="Equipped">Non-null empty equipped collection.</param>
public sealed record EndgameRefusalResponse(
    bool Enabled,
    bool Ok,
    string System,
    string Code,
    string Message,
    IReadOnlyList<object> Items,
    IReadOnlyList<object> Entries,
    IReadOnlyList<object> Unlocked,
    IReadOnlyList<object> Equipped);
