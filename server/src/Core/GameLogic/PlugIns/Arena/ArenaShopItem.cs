// <copyright file="ArenaShopItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

/// <summary>An item sold in the Arena Honor Points shop.</summary>
public sealed class ArenaShopItem
{
    public string Key { get; set; } = string.Empty;
    public byte Group { get; set; }
    public short Number { get; set; }
    public int PricePoints { get; set; }
    public string Category { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
}
