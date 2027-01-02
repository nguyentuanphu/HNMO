// <copyright file="ShopPresetLevel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>The item level of one shop item before and after a preset.</summary>
/// <param name="ItemId">The id of the shop item.</param>
/// <param name="Before">The item level before.</param>
/// <param name="After">The item level after.</param>
public sealed record ShopPresetLevel(Guid ItemId, byte Before, byte After);
