// <copyright file="OnboardingConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for <see cref="OnboardingPlugIn"/>.</summary>
public class OnboardingConfiguration
{
    /// <summary>Gets or sets a value indicating whether the interactive onboarding guide is active.</summary>
    public bool GuideEnabled { get; set; } = true;

    /// <summary>Gets or sets the maximum character level considered new for onboarding startup.</summary>
    public int NewCharacterMaxLevel { get; set; } = 10;

    /// <summary>Gets or sets the configured onboarding guide steps.</summary>
    public IList<OnboardingStepConfig> Steps { get; set; } =
    [
        new()
        {
            Id = "talk-merchant",
            Kind = "TalkToNpc",
            Target = 1,
            TitleEn = "Talk to a merchant",
            TitleVi = "Nói chuyện với một thương nhân",
            HintEn = "Click an NPC in town; the arrow points to the nearest merchant. Merchants sell potions, weapons and armour.",
            HintVi = "Bấm vào một NPC trong thành; mũi tên chỉ tới thương nhân gần nhất. Thương nhân bán bình máu, vũ khí và giáp.",
            Reward = new() { Zen = 10_000, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "kill-10",
            Kind = "KillMonsters",
            Target = 10,
            TitleEn = "Defeat 10 monsters",
            TitleVi = "Hạ gục 10 quái vật",
            HintEn = "Open your bag (I) to equip your starter weapon if needed, then walk out of town and click a monster to attack it.",
            HintVi = "Mở túi đồ (I) để trang bị vũ khí tân thủ nếu cần, rồi đi ra khỏi thành và bấm vào quái vật để tấn công.",
            Reward = new()
            {
                Zen = 20_000,
                Items = [new() { Group = 14, Number = 1, Level = 0, Count = 2 }],
                CoinType = CashShopCoinType.GoblinPoints,
            },
        },
        new()
        {
            Id = "use-potion",
            Kind = "UseItem",
            Target = 1,
            ItemGroup = 14,
            TitleEn = "Drink a potion",
            TitleVi = "Uống một bình thuốc",
            HintEn = "Right-click a potion in your bag (I), or press Q, W, E or R.",
            HintVi = "Bấm chuột phải vào bình thuốc trong túi đồ (I), hoặc nhấn Q, W, E hay R.",
            Reward = new() { Zen = 10_000, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "level-5",
            Kind = "ReachLevel",
            Target = 5,
            TitleEn = "Reach level 5",
            TitleVi = "Đạt cấp 5",
            HintEn = "Defeat monsters to gain experience.",
            HintVi = "Hạ gục quái vật để nhận kinh nghiệm.",
            Reward = new() { Zen = 30_000, Coins = 5, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "add-points",
            Kind = "AddStatPoints",
            Target = 5,
            TitleEn = "Add 5 stat points",
            TitleVi = "Cộng 5 điểm",
            HintEn = "Open the character window (C) and click + next to a stat.",
            HintVi = "Mở cửa sổ nhân vật (C) và bấm + bên cạnh một chỉ số.",
            Reward = new() { Zen = 20_000, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "use-skill",
            Optional = true,
            Kind = "UseSkill",
            Target = 3,
            TitleEn = "Hit monsters 3 times with a skill",
            TitleVi = "Dùng kỹ năng đánh quái 3 lần",
            HintEn = "Put a skill on the keys 1-5, choose it and right-click a monster.",
            HintVi = "Gán kỹ năng vào phím 1-5, chọn nó rồi bấm chuột phải vào quái vật.",
            Reward = new() { Zen = 20_000, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "open-missions",
            Optional = true,
            Kind = "OpenMissions",
            Target = 1,
            TitleEn = "Look at the daily missions",
            TitleVi = "Xem nhiệm vụ hằng ngày",
            HintEn = "Press J: daily and weekly missions give zen, items and coins.",
            HintVi = "Nhấn J: nhiệm vụ hằng ngày và hằng tuần cho Zen, vật phẩm và xu.",
            Reward = new() { Zen = 10_000, Coins = 5, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "join-party",
            Optional = true,
            Kind = "JoinParty",
            Target = 1,
            TitleEn = "Join a party",
            TitleVi = "Vào một tổ đội",
            HintEn = "Press P, or click another player and ask them to party. Hunting together gives more experience.",
            HintVi = "Nhấn P, hoặc bấm vào người chơi khác để mời vào tổ đội. Săn cùng nhau được nhiều kinh nghiệm hơn.",
            Reward = new() { Zen = 20_000, Coins = 5, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "level-20",
            Kind = "ReachLevel",
            Target = 20,
            TitleEn = "Reach level 20",
            TitleVi = "Đạt cấp 20",
            HintEn = "Hunt stronger monsters a little further from town.",
            HintVi = "Săn quái mạnh hơn ở xa thành hơn một chút.",
            Reward = new() { Zen = 50_000, Coins = 10, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "open-cash-shop",
            Optional = true,
            Kind = "OpenCashShop",
            Target = 1,
            TitleEn = "Open the cash shop",
            TitleVi = "Mở cửa hàng xu",
            HintEn = "Press X in town. Coins come from missions, events, bosses and playing time.",
            HintVi = "Nhấn X trong thành. Xu có từ nhiệm vụ, sự kiện, boss và thời gian chơi.",
            Reward = new() { Zen = 10_000, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "walk-fountain",
            Enabled = false,
            Kind = "WalkTo",
            Target = 1,
            MapNumber = 0,
            X = 135,
            Y = 128,
            Radius = 5,
            TitleEn = "Walk to the fountain of Lorencia",
            TitleVi = "Đi tới đài phun nước ở Lorencia",
            HintEn = "Follow the arrow.",
            HintVi = "Đi theo mũi tên.",
            Reward = new() { Zen = 5_000, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "enter-noria",
            Enabled = false,
            Kind = "EnterMap",
            Target = 1,
            MapNumber = 3,
            TitleEn = "Visit Noria",
            TitleVi = "Ghé thăm Noria",
            HintEn = "Press M and choose Noria.",
            HintVi = "Nhấn M và chọn Noria.",
            Reward = new() { Zen = 5_000, CoinType = CashShopCoinType.GoblinPoints },
        },
    ];

    /// <summary>Gets or sets the final reward when all required onboarding steps are completed.</summary>
    public HnmoRewardConfig FinalReward { get; set; } = new()
    {
        Zen = 200_000,
        Items = [new() { Group = 14, Number = 13, Level = 0, Count = 1 }],
        Coins = 50,
        CoinType = CashShopCoinType.GoblinPoints,
    };

    /// <summary>Gets or sets a value indicating whether step/final rewards are granted once per account.</summary>
    public bool GiftsPerAccount { get; set; } = true;

    /// <summary>Gets or sets the starter kit configuration.</summary>
    public OnboardingStarterKitConfig StarterKit { get; set; } = new();

    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "../save/onboarding.json";
}
