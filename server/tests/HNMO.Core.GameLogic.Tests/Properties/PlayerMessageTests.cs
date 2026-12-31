// <copyright file="PlayerMessageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Properties;

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.GameLogic.Properties;

/// <summary>Tests the texts for players in both languages.</summary>
[TestFixture]
internal class PlayerMessageTests
{
    /// <summary>How many places each text has.</summary>
    private const string Places = """
        AccountActiveInOtherSeason:1 AllianceNeedsGuildMembers:1 GuildCreationNeedsLevel:1 AccountChatBannedResult:3 AccountHasBeenBanned:2 AccountOfHasBeenBanned:2 AccountPendingSaveSettlement:1 ArgumentInvalidType:2 BloodCastleArchangelAquiredMessageFormat:2
        BloodCastleCrystalStatusDestroyed:1 CantEnterEventWithItem:1 CashShopBoostStarted:1 CashShopCharacterClassUnlocked:1 CastleSiegeBeginsAt:1 CastleSiegeBeginsSoon:1 CastleSiegeIsRunning:1 CastleSiegeUnregisterLosesMarks:1
        CharacterHasNoStatAttribute:1
        CharacterInfoAccountNameFormat:1 CharacterInfoFormat:19 CharacterNotFound:1 ChatBanMinutesRemaining:1 ChatBanRemoved:2 ChatBanSecondsRemaining:1
        CommandDoesNotExist:1 CommandExtensionsArgumentInvalidType:2 CommandExtensionsInvalidArgumentCount:2 CommandExtensions_RequiredArgumentMissing:1
        CommandNeedsArguments:2 CommandResultPlayerDisconnected:2 CrywolfAltarCooldown:1 CrywolfAltarNotAvailable:1 CrywolfAttackStartsInMinutes:1
        CrywolfAttackStartsInSeconds:1 CrywolfBalgassKilled:1 CrywolfBarrierStatus:2 CrywolfContractAttempt:2 CrywolfContractAttemptInfo:1
        CrywolfContractCancelled:1 CrywolfContractRequirement:1 CrywolfContractValid:1 CrywolfContractValidToOthers:2 CrywolfContractWrongPosition:1
        CrywolfContractsStartInMinutes:1 CrywolfContractsStartInSeconds:1 CrywolfCurrentScore:1 CrywolfDarkElfKilled:2 CrywolfProceeds:1 CrywolfRankResult:2
        CrywolfRunsOnOtherServer:1 DiscordLinkCode:2 DiscordLinkCodeCooldown:1 DiscordLinked:2 DiscordNotifications:1 DuelBattleBeginsInSecondsFormat:1
        FindTheGmRewardReceived:3 FindTheGmWinnerBroadcast:2 FindTheGmZenCapped:1
        GensContributionGainedFormat:1 GensContributionLostFormat:1 GensKillAbuseLimitFormat:1 GensKillAbuseWarningFormat:3 GoblinPointsForPlayTime:1
        GuildDisconnectResult:2 GuildNotFound:1 HostUpdateRestartInMinutes:1 IllusionTempleRelicDroppedFormat:1 IllusionTempleRelicPickedUpFormat:1
        IllusionTempleScoreFormat:2 ImperialGuardianLevelTooLow:1 InvalidCharacterLevel:1 InvalidMerchantId:1 InvalidMoneyAmount:1 InvalidResetsWithLimits:1
        InvalidStatValue:1 InvalidStatValueRange:2 InvasionMonsterDefeated:3 ItemBoxRequiresLevel:1 ItemCreatedResult:2 ItemGroupNumberNotExists:2
        ItemLevelExceeded:1 KanturuRequiredItemDestroyed:1 KillAllMonstersFormat:1 LanguageChanged:2 LevelInformation:2 LevelUpCongrats:1 LevelUpPointsInfo:2
        MapNotFound:1 MasterLevelInfo:2 MasterLevelUpCongrats:1 MasterLevelUpPointsInfo:2 MaximumAttributeValueReachedFormat:2 MaximumResetsReached:1
        MiniGameCantStartWithLessThanPlayers:1 MiniGameCharacterLevelTooHighFormat:1 MiniGameCharacterLevelTooLowFormat:1 MiniGameEntranceFeeRequiredFormat:1
        MiniGameForceRestartFormat:1 MiniGameForceStartInitiatedFormat:1 MiniGameForceStartUnavailableFormat:1 MiniGameNotOpenFormat:1
        MiniGameStartsInMinutesFormat:2 MissingMapRequirement:1 MoneyInfo:2 MonsterCreatedByGameMaster:2 MonsterNotFoundById:1 MonsterNotFoundByNumber:1
        MossGambleWon:1 MovedPlayerResult:5 MuHelperCantHandleStatus:1 MuHelperMaximumLevel:1 MuHelperMinimumLevel:1 MuHelperRequiresMoney:1
        NextResetInfoCompactNoItem:5 NextResetInfoCompactWithItem:7 NotEnoughItemsForReset:2 NotEnoughItemsForStatReset:2 NotEnoughMoneyForReset:1
        NotEnoughMoneyForStatReset:1 NotEnoughMoneyToEnter:1 NpcNotFoundById:1 NpcRemovedById:1 OfflineTradeDeniedNotEnoughZen:1 OfflineWhisperReceiverFull:1 OfflineWhisperStored:1
        OnlineCountInfo:3 PickupLimitReached:1 PkClearTargetNotPlayerKiller:1 PkClearedResult:2 PlayerEnteredGameMessage:1 PlayerIsAlreadyInParty:1 PlayerNotAcceptingRequestsFormat:1
        PlayerKillLevelRangeError:2 PlayerKillStateChangeResult:5 PlayerNamesDontMatch:2 PlayerShopCoinsPaid:2 PlayerShopCoinsReceived:2
        PlayerShopCurrencyNotAllowed:1 PlayerShopItemPriceNotPayableExactly:2 PlayerShopNotEnoughCurrency:2 PlayerShopPriceCommandUsage:1
        PlayerShopPriceItemNotFound:1 PlayerShopPriceListEntry:4 PlayerShopPriceListEntryWithoutPrice:2 PlayerShopPriceRemoved:1 PlayerShopPriceSet:3
        PlayerShopPriceTooHigh:2 PlayerShopUnknownCurrency:2 RaklionBattleFailed:1 RaklionDurationHoursMinutes:2 RaklionDurationMinutes:1
        RaklionHatcheryOpensIn:1 RaklionSelupanAppeared:1 RaklionSelupanDefeated:2 RequestedLanguageNotFound:1 RequestedPlayerForParty:1
        RequiredArgumentNotUsed:1 RequiredLevelForReset:1 RequiredLevelForStatReset:1 ResetsInfo:2 SelfDefenseDiminishesFormat:2 SelfDefenseInitiatedFormat:2
        SetLevelResult:1 SetLevelUpPointsResult:1 SetMasterLevelResult:1 SetMasterLevelUpPointsResult:1 SetMoneyResult:1 SetResetsResult:1 SetStatResult:3
        SkillLearned:1 SkipWaitAnnouncedFormat:1 StatPointInfo:2 StatsResetSuccessfully:1 SummonPartyCountdownFormat:1 TalkingNotImplementedFormat:2 TimeLimitedItemEnded:1
        UnbanAccountOfCharacterResult:2 UnbanAccountResult:2 UnknownAttribute:1 UnknownWarpIndex:1 VipActiveNotice:2 VipExpiringNotice:2 WorldChatMessage:2
        YouAreChatBanned:1 YouGotKilledBy:1
        """;

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    [Test]
    public void BothLanguagesHaveAllTexts()
    {
        var names = typeof(PlayerMessage).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(x => x.PropertyType == typeof(string)).Select(x => x.Name).ToList();
        Assert.That(names, Has.Count.EqualTo(412));
        Assert.That(GetTexts(CultureInfo.InvariantCulture).Keys, Is.EquivalentTo(names));
        Assert.That(GetTexts(Vietnamese).Keys, Is.EquivalentTo(names));
    }

    [Test]
    public void TextsAreComplete()
    {
        var vietnamese = GetTexts(Vietnamese);
        foreach (var (name, english) in GetTexts(CultureInfo.InvariantCulture))
        {
            Assert.That(english.Trim(), Is.EqualTo(english).And.Not.Empty, name);
            Assert.That(vietnamese[name].Trim(), Is.EqualTo(vietnamese[name]).And.Not.Empty, name);
            var used = GetPlaceholders(english);
            Assert.That(GetPlaceholders(vietnamese[name]), Is.EqualTo(used), name);
            Assert.That(used, Is.EqualTo(Enumerable.Range(0, used.Count)), name);
            object[] values = [.. used.Cast<object>()];
            Assert.That(() => string.Format(CultureInfo.InvariantCulture, english, values), Throws.Nothing, name);
            Assert.That(() => string.Format(CultureInfo.InvariantCulture, vietnamese[name], values), Throws.Nothing, name);
        }
    }

    /// <summary>175 texts have places for the values of their callers. All other texts have none.</summary>
    [Test]
    public void TextsHaveTheirPlaces()
    {
        var expected = Places.Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':')).ToDictionary(x => x[0], x => int.Parse(x[1], CultureInfo.InvariantCulture));
        Assert.That(expected, Has.Count.EqualTo(185));
        foreach (var (name, text) in GetTexts(CultureInfo.InvariantCulture))
        {
            Assert.That(GetPlaceholders(text), Has.Count.EqualTo(expected.GetValueOrDefault(name)), name);
        }
    }

    [Test]
    public void CultureSelectsTheLanguage()
    {
        PlayerMessage.Culture = CultureInfo.InvariantCulture;
        Assert.That(PlayerMessage.InventoryFull, Is.EqualTo("Your inventory is full."));
        PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
        Assert.That(PlayerMessage.InventoryFull, Is.EqualTo("Hành trang của bạn đã đầy."));
    }

    [Test]
    public void TimeLimitedItemMessagesExistInBothLanguages()
    {
        PlayerMessage.Culture = CultureInfo.InvariantCulture;
        Assert.Multiple(() =>
        {
            Assert.That(PlayerMessage.PurchasedBoostIsActive, Is.Not.Empty);
            Assert.That(string.Format(CultureInfo.InvariantCulture, PlayerMessage.TimeLimitedItemEnded, "Ring"), Does.Contain("Ring"));
        });

        PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
        Assert.Multiple(() =>
        {
            Assert.That(PlayerMessage.PurchasedBoostIsActive, Is.Not.Empty);
            Assert.That(string.Format(CultureInfo.InvariantCulture, PlayerMessage.TimeLimitedItemEnded, "Nhẫn"), Does.Contain("Nhẫn"));
        });
    }

    private static Dictionary<string, string> GetTexts(CultureInfo culture)
        => PlayerMessage.ResourceManager.GetResourceSet(culture, true, false)!.Cast<DictionaryEntry>().ToDictionary(x => (string)x.Key, x => (string)x.Value!);

    private static List<int> GetPlaceholders(string text)
        => [.. Regex.Matches(text, @"\{(\d+)[^}]*\}").Select(x => int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().Order()];
}
