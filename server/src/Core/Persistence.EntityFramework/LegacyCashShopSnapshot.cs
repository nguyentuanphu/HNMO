// <copyright file="LegacyCashShopSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Parsed snapshot values extracted from a legacy 1.0.9 <c>CashShopStorageItem.GiftMessage</c> JSON payload.</summary>
/// <param name="ItemGroup">The item group, if present.</param>
/// <param name="ItemNumber">The item number, if present.</param>
/// <param name="ItemLevel">The item level, defaulting to <c>0</c>.</param>
/// <param name="Quantity">The item quantity, defaulting to <c>1</c>.</param>
/// <param name="Duration">The item duration, defaulting to <see cref="TimeSpan.Zero"/>.</param>
/// <param name="SanitizedMessage">User-facing plain-text gift message extracted from the payload, or <c>null</c> if none.</param>
public sealed record LegacyCashShopSnapshot(
    short? ItemGroup,
    short? ItemNumber,
    short? ItemLevel,
    int? Quantity,
    TimeSpan? Duration,
    string? SanitizedMessage);
