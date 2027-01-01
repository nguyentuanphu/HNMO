// <copyright file="EventBagResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EventBag;

/// <summary>Localized result returned by event-bag list, deposit, withdraw, and malformed-request handlers.</summary>
/// <param name="Ok">Whether the operation succeeded.</param>
/// <param name="ErrorCode">Empty on success; otherwise a short error code.</param>
/// <param name="Message">Localized English or Vietnamese message.</param>
/// <param name="Entries">Current event-bag entries (slots 0–31) after the operation.</param>
public sealed record EventBagResult(
    bool Ok,
    string ErrorCode,
    string Message,
    IReadOnlyList<EventBagEntry> Entries);
