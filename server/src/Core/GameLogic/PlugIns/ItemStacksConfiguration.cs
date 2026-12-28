// <copyright file="ItemStacksConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for <see cref="ItemStacksPlugIn"/>.</summary>
public class ItemStacksConfiguration
{
    /// <summary>Gets or sets a value indicating whether HNMO item stacking rules apply.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the coin type used to unlock non-free stack kinds.</summary>
    public CashShopCoinType UnlockCoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the configured item stack kinds.</summary>
    public List<ItemStackKind> Kinds { get; set; } =
    [
        new()
        {
            Key = "potions",
            NameEn = "Potions and scrolls",
            NameVi = "Bình thuốc và cuộn giấy",
            Free = true,
            Limit = 255,
            UnlockPrice = 500,
            Items = ["14:0-10", "14:35-40", "14:94"],
        },
        new()
        {
            Key = "tickets",
            NameEn = "Event tickets and keys",
            NameVi = "Vé và chìa khoá sự kiện",
            Free = true,
            Limit = 255,
            UnlockPrice = 500,
            Items = ["14:17-19", "13:16-18", "13:29", "13:49-51", "14:28-29", "14:101-111"],
        },
        new()
        {
            Key = "jewels",
            NameEn = "Jewels",
            NameVi = "Ngọc",
            Free = false,
            Limit = 255,
            UnlockPrice = 500,
            Items = ["14:13-14", "14:16", "14:22", "14:31", "12:15", "14:41-44"],
        },
        new()
        {
            Key = "boxes",
            NameEn = "Boxes and quest items",
            NameVi = "Hộp và vật phẩm nhiệm vụ",
            Free = false,
            Limit = 255,
            UnlockPrice = 500,
            Items = ["14:11-12", "14:20-21", "14:23-26", "12:32-34", "14:32-34", "14:45-52", "14:54-59", "14:85-93", "14:95-100"],
        },
        new()
        {
            Key = "materials",
            NameEn = "Crafting materials",
            NameVi = "Nguyên liệu chế tạo",
            Free = false,
            Limit = 255,
            UnlockPrice = 500,
            Items = ["13:14", "13:32-36", "13:52-53", "12:26", "14:53"],
        },
    ];

    /// <summary>Gets or sets the shared state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string FileName { get; set; } = "hnmo-state.json";
}
