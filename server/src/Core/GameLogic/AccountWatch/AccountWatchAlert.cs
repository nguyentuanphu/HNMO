// <copyright file="AccountWatchAlert.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AccountWatch;

/// <summary>A single account watch alert entry.</summary>
/// <param name="Kind">Alert category.</param>
/// <param name="TimestampUtc">UTC time the alert fired.</param>
/// <param name="MessageEn">English message.</param>
/// <param name="MessageVi">Vietnamese message.</param>
public sealed record AccountWatchAlert(
    AccountWatchAlertKind Kind,
    DateTimeOffset TimestampUtc,
    string MessageEn,
    string MessageVi);
