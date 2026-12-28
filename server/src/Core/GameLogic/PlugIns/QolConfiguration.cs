// <copyright file="QolConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="QolPlugIn"/>.</summary>
public class QolConfiguration
{
    /// <summary>Gets or sets a value indicating whether QoL features are enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "save/hnmo-qol.json";

    /// <summary>Gets or sets a value indicating whether <c>/requests</c> is allowed.</summary>
    public bool RequestsToggleEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether <c>/srvinfo</c> is allowed.</summary>
    public bool ServerInfoEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether <c>/mine</c> and <c>/qolmine</c> are allowed.</summary>
    public bool MiningEnabled { get; set; }

    /// <summary>Gets or sets the cooldown in seconds between mining attempts.</summary>
    public int MiningCooldownSeconds { get; set; } = 15;

    /// <summary>Gets or sets the required pickaxe/tool item group (<c>-1</c> for none).</summary>
    public int MiningRequiredItemGroup { get; set; } = -1;

    /// <summary>Gets or sets the required pickaxe/tool item number.</summary>
    public int MiningRequiredItemNumber { get; set; }

    /// <summary>Gets or sets allowed map numbers where mining may occur.</summary>
    public IList<int> MiningAllowedMapNumbers { get; set; } = [0, 2, 3];

    /// <summary>Gets or sets weighted mining reward definitions.</summary>
    public IList<QolMiningRewardConfig> MiningRewards { get; set; } =
    [
        new() { Weight = 55, NameEn = "Small Gold Ore (50,000 Zen)", NameVi = "Quặng Vàng Nhỏ (50,000 Zen)", Zen = 50_000 },
        new() { Weight = 20, NameEn = "Rich Ore Vein (200,000 Zen)", NameVi = "Mạch Quặng Lớn (200,000 Zen)", Zen = 200_000 },
        new() { Weight = 10, NameEn = "Jewel of Chaos", NameVi = "Ngọc Hỗn Nguyên (Chaos)", ItemGroup = 12, ItemNumber = 15 },
        new() { Weight = 8, NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện (Bless)", ItemGroup = 14, ItemNumber = 13 },
        new() { Weight = 5, NameEn = "Jewel of Soul", NameVi = "Ngọc Tâm Linh (Soul)", ItemGroup = 14, ItemNumber = 14 },
        new() { Weight = 2, NameEn = "Jewel of Life", NameVi = "Ngọc Sinh Mệnh (Life)", ItemGroup = 14, ItemNumber = 16 },
    ];
}
