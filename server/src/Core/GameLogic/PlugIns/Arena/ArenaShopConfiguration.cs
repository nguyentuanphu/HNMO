// <copyright file="ArenaShopConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>An item sold in the Arena Honor Points shop.</summary>
public sealed class ArenaShopItem
{
    public string Key { get; set; } = string.Empty;
    public byte Group { get; set; }
    public short Number { get; set; }
    public int PricePoints { get; set; }
}

/// <summary>Configuration for <see cref="ArenaShopPlugIn"/>.</summary>
public sealed class ArenaShopConfiguration
{
    [Display(Name = nameof(PlugInResources.ArenaShopConfiguration_Items_Name), Description = nameof(PlugInResources.ArenaShopConfiguration_Items_Description), ResourceType = typeof(PlugInResources))]
    public List<ArenaShopItem> Items { get; set; } = CreateDefaultItems();

    private static List<ArenaShopItem> CreateDefaultItems() =>
    [
        new() { Key = "bless", Group = 14, Number = 13, PricePoints = 50 },
        new() { Key = "soul", Group = 14, Number = 14, PricePoints = 80 },
        new() { Key = "chaos", Group = 12, Number = 15, PricePoints = 60 },
        new() { Key = "life", Group = 14, Number = 16, PricePoints = 120 },
        new() { Key = "creation", Group = 14, Number = 22, PricePoints = 150 },
        new() { Key = "tol", Group = 14, Number = 53, PricePoints = 200 },
        new() { Key = "toca", Group = 14, Number = 96, PricePoints = 250 },
        new() { Key = "toip", Group = 13, Number = 82, PricePoints = 300 },
        new() { Key = "bc-ticket", Group = 13, Number = 47, PricePoints = 40 },
        new() { Key = "ds-ticket", Group = 14, Number = 19, PricePoints = 40 },
        new() { Key = "cc-armor", Group = 13, Number = 29, PricePoints = 40 },
        new() { Key = "firecracker", Group = 14, Number = 63, PricePoints = 10 },
        new() { Key = "xmas-firecracker", Group = 14, Number = 99, PricePoints = 10 },
    ];
}
