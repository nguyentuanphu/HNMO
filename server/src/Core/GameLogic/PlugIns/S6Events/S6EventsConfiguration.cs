// <copyright file="S6EventsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Exchange tier for Cherry Blossom or Lucky Coin.</summary>
public sealed class S6ExchangeTier
{
    /// <summary>Gets or sets the required item count.</summary>
    public int RequiredCount { get; set; } = 10;

    /// <summary>Gets or sets the Zen reward.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets the coin reward.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the item reward options (<c>group:number</c>).</summary>
    public List<string> RewardItems { get; set; } = [];
}

/// <summary>Configuration for <see cref="S6EventsPlugIn"/>.</summary>
public sealed class S6EventsConfiguration
{
    /// <summary>Gets or sets a value indicating whether Season 6 events are enabled.</summary>
    [Display(Name = nameof(PlugInResources.S6EventsConfiguration_Enabled_Name), Description = nameof(PlugInResources.S6EventsConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the time zone ID for daily schedules.</summary>
    [MaxLength(64)]
    [Display(Name = nameof(PlugInResources.S6EventsConfiguration_TimeZone_Name), Description = nameof(PlugInResources.S6EventsConfiguration_TimeZone_Description), ResourceType = typeof(PlugInResources))]
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets the JSON state file path.</summary>
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.S6EventsConfiguration_FileName_Name), Description = nameof(PlugInResources.S6EventsConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "save/hnmo-s6-events.json";

    /// <summary>Gets or sets the target game server ID (<c>-1</c> = first).</summary>
    public int GameServerId { get; set; } = -1;

    // Last Man Standing
    public bool LmsEnabled { get; set; } = true;
    public List<string> LmsDailyTimes { get; set; } = ["20:30"];
    public int LmsRegistrationMinutes { get; set; } = 3;
    public int LmsDurationMinutes { get; set; } = 10;
    public int LmsMinPlayers { get; set; } = 2;
    public int LmsMinLevel { get; set; } = 50;
    public int LmsEntryFeeZen { get; set; }
    public short LmsArenaMapNumber { get; set; } = 64;
    public byte LmsArenaX { get; set; } = 140;
    public byte LmsArenaY { get; set; } = 125;
    public short LmsReturnMapNumber { get; set; }
    public byte LmsReturnX { get; set; } = 130;
    public byte LmsReturnY { get; set; } = 130;
    public CashShopCoinType LmsRewardCoinType { get; set; } = CashShopCoinType.WCoinC;
    public int LmsRewardCoins { get; set; } = 100;
    public long LmsRewardZen { get; set; } = 5_000_000;
    public byte LmsRewardItemGroup { get; set; } = 14;
    public short LmsRewardItemNumber { get; set; } = 14;
    public byte LmsRewardItemLevel { get; set; }
    public int LmsRewardItemCount { get; set; } = 1;
    public string LmsExtraPrize { get; set; } = string.Empty;

    // Cherry Blossom (/blossom / NPC 450)
    public bool CherryBlossomEnabled { get; set; } = true;
    public short CherryBlossomNpcNumber { get; set; } = 450;
    public byte CherryBlossomItemGroup { get; set; } = 14;
    public short CherryBlossomItemNumber { get; set; } = 90;
    public List<S6ExchangeTier> CherryBlossomTiers { get; set; } =
    [
        new() { RequiredCount = 10, Zen = 500_000, RewardItems = ["14:85", "14:86"] },
        new() { RequiredCount = 50, Coins = 20, RewardItems = ["14:87"] },
        new() { RequiredCount = 255, Coins = 100, RewardItems = ["14:14", "14:16"] },
    ];

    // Lucky Coin (/luckycoin / Delgado NPC 478)
    public bool LuckyCoinEnabled { get; set; } = true;
    public short LuckyCoinNpcNumber { get; set; } = 478;
    public byte LuckyCoinItemGroup { get; set; } = 14;
    public short LuckyCoinItemNumber { get; set; } = 100;
    public int LuckyCoinDropRatePer10k { get; set; } = 1000;
    public List<S6ExchangeTier> LuckyCoinTiers { get; set; } =
    [
        new() { RequiredCount = 10, Zen = 1_000_000, Coins = 10 },
        new() { RequiredCount = 20, Coins = 25, RewardItems = ["14:13"] },
        new() { RequiredCount = 30, Coins = 60, RewardItems = ["14:22"] },
    ];

    // Loren Deep (/loren)
    public bool LorenDeepEnabled { get; set; } = true;
    public List<string> LorenDeepDailyTimes { get; set; } = ["20:00"];
    public int LorenDeepDurationMinutes { get; set; } = 30;
    public short LorenDeepMapNumber { get; set; } = 30;
    public int LorenDeepCommonAssaultWeight { get; set; } = 50;
    public int LorenDeepSpecialRaidWeight { get; set; } = 50;
    public string LorenDeepExtraPrize { get; set; } = string.Empty;

    // Mining / Pandora Pick (/mine repair, NPCs 605/606/607)
    public bool MiningEnabled { get; set; } = true;
    public int MiningChanceDenominator { get; set; } = 1_000_000;
    public int[] MiningSmallRates { get; set; } = [475000, 491667, 496429, 467188, 475126];
    public int[] MiningMediumRates { get; set; } = [475000, 491667, 463333, 469118, 476632];
    public int[] MiningLargeRates { get; set; } = [475000, 491667, 479310, 475385, 475311];
    public int[] MiningPandoraRates { get; set; } = [25000, 19000, 18000];
    public int MiningRepairMaxDurability { get; set; } = 255;

    // Mu Rummy (/rummy & F5 6C -> F5 6D)
    public bool MuRummyEnabled { get; set; } = true;
    public int MuRummyCardPieceDropRatePer10k { get; set; } = 50;
    public int MuRummyRequiredPieces { get; set; } = 24;
    public int MuRummyRewardScoreFirst { get; set; } = 250;
    public int MuRummyRewardScoreSecond { get; set; } = 400;

    // Christmas (/xmas & NPCs 465..477)
    public bool XMasEnabled { get; set; } = true;
    public int XMasBuffDurationSeconds { get; set; } = 1800;
    public int XMasMinReset { get; set; }
    public int XMasGiftCooldownMinutes { get; set; } = 60;
    public string XMasFirstDay { get; set; } = "12-01";
    public string XMasLastDay { get; set; } = "01-06";
    public int XMasGiftsPerAccountPerDay { get; set; } = 3;
}
