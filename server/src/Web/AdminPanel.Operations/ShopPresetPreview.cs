// <copyright file="ShopPresetPreview.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>What a preset, or taking the presets back, changes in all NPC shops. Nothing is changed by looking at it.</summary>
/// <param name="Preset">The preset; <c>null</c>, when the levels from before the presets come back.</param>
/// <param name="Shops">The NPCs whose shop changes, with the number of items.</param>
/// <param name="Levels">The items which get another level.</param>
/// <param name="Unchanged">The number of weapons, shields and pieces of armor which stay as they are.</param>
/// <param name="TooExpensive">The number of items which would cost more Zen than a player can carry.</param>
public sealed record ShopPresetPreview(ShopPreset? Preset, IReadOnlyList<(string Name, int Items)> Shops, IReadOnlyList<ShopPresetLevel> Levels, int Unchanged, int TooExpensive);
