// <copyright file="HnmoActivityRowFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// The filters of an activity log query which a row backend can apply before it returns rows. A missing filter matches
/// everything. Text is compared without regard to case.
/// </summary>
/// <param name="Kind">The persisted numeric activity kind.</param>
/// <param name="PvpMode">The persisted numeric PvP mode.</param>
/// <param name="FromUtc">The inclusive lower bound.</param>
/// <param name="ToUtc">The inclusive upper bound.</param>
/// <param name="Account">A part of the account or of the partner's account; with <paramref name="PairAccount"/> the whole name.</param>
/// <param name="PairAccount">The whole name of the other account of a pair, in either direction. Ignored without <paramref name="Account"/>.</param>
/// <param name="Character">A part of the character's or of the partner character's name.</param>
/// <param name="Item">A part of the item summary, item ids, item serials or details.</param>
/// <param name="ItemSerial">The exact origin serial of an item.</param>
public sealed record HnmoActivityRowFilter(
    int? Kind = null,
    int? PvpMode = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    string? Account = null,
    string? PairAccount = null,
    string? Character = null,
    string? Item = null,
    Guid? ItemSerial = null);
