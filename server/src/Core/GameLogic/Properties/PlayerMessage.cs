// <copyright file="PlayerMessage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Properties;

using System.ComponentModel;
using System.Globalization;
using System.Resources;

/// <summary>
/// The messages for players.
/// </summary>
public class PlayerMessage
{
    internal PlayerMessage()
    {
    }

    /// <summary>Gets the manager of the texts.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static ResourceManager ResourceManager { get; } = new("HNMO.GameLogic.Properties.PlayerMessage", typeof(PlayerMessage).Assembly);

    /// <summary>Gets or sets the culture of the texts. Without one, that of the user interface is taken.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets the text <c>AccountActiveInOtherSeason</c>.</summary>
    public static string AccountActiveInOtherSeason => GetText(nameof(AccountActiveInOtherSeason));

    /// <summary>Gets the text <c>AccountChatBannedResult</c>.</summary>
    public static string AccountChatBannedResult => GetText(nameof(AccountChatBannedResult));

    /// <summary>Gets the text <c>AccountHasBeenBanned</c>.</summary>
    public static string AccountHasBeenBanned => GetText(nameof(AccountHasBeenBanned));

    /// <summary>Gets the text <c>AccountNotFound</c>.</summary>
    public static string AccountNotFound => GetText(nameof(AccountNotFound));

    /// <summary>Gets the text <c>AccountOfHasBeenBanned</c>.</summary>
    public static string AccountOfHasBeenBanned => GetText(nameof(AccountOfHasBeenBanned));

    /// <summary>Gets the text <c>AccountPendingSaveSettlement</c>.</summary>
    public static string AccountPendingSaveSettlement => GetText(nameof(AccountPendingSaveSettlement));

    /// <summary>Gets the text <c>SaveConflictsDisconnected</c>.</summary>
    public static string SaveConflictsDisconnected => GetText(nameof(SaveConflictsDisconnected));

    /// <summary>Gets the text <c>SharedCoinsMustSyncBeforeTrade</c>.</summary>
    public static string SharedCoinsMustSyncBeforeTrade => GetText(nameof(SharedCoinsMustSyncBeforeTrade));

    /// <summary>Gets the text <c>AccountPropertyNotFound</c>.</summary>
    public static string AccountPropertyNotFound => GetText(nameof(AccountPropertyNotFound));

    /// <summary>Gets the text <c>AddingMultiplePointsWhileMiniGameNotAllowed</c>.</summary>
    public static string AddingMultiplePointsWhileMiniGameNotAllowed => GetText(nameof(AddingMultiplePointsWhileMiniGameNotAllowed));

    /// <summary>Gets the text <c>AllianceChatMirrored</c>.</summary>
    public static string AllianceChatMirrored => GetText(nameof(AllianceChatMirrored));

    /// <summary>Gets the text <c>AllianceNeedsGuildMembers</c>.</summary>
    public static string AllianceNeedsGuildMembers => GetText(nameof(AllianceNeedsGuildMembers));

    /// <summary>Gets the text <c>AlreadyInDuel</c>.</summary>
    public static string AlreadyInDuel => GetText(nameof(AlreadyInDuel));

    /// <summary>Gets the text <c>ArgumentInvalidType</c>.</summary>
    public static string ArgumentInvalidType => GetText(nameof(ArgumentInvalidType));

    /// <summary>Gets the text <c>AtlansNoRiding</c>.</summary>
    public static string AtlansNoRiding => GetText(nameof(AtlansNoRiding));

    /// <summary>Gets the text <c>AttributeNotAvailable</c>.</summary>
    public static string AttributeNotAvailable => GetText(nameof(AttributeNotAvailable));

    /// <summary>Gets the text <c>AvailableLanguagesCaption</c>.</summary>
    public static string AvailableLanguagesCaption => GetText(nameof(AvailableLanguagesCaption));

    /// <summary>Gets the text <c>AwardMoneyFailByFullInventory</c>.</summary>
    public static string AwardMoneyFailByFullInventory => GetText(nameof(AwardMoneyFailByFullInventory));

    /// <summary>Gets the text <c>BloodCastleArchangelAquiredMessageFormat</c>.</summary>
    public static string BloodCastleArchangelAquiredMessageFormat => GetText(nameof(BloodCastleArchangelAquiredMessageFormat));

    /// <summary>Gets the text <c>BloodCastleCrystalStatusDestroyed</c>.</summary>
    public static string BloodCastleCrystalStatusDestroyed => GetText(nameof(BloodCastleCrystalStatusDestroyed));

    /// <summary>Gets the text <c>CantDeleteGuildMember</c>.</summary>
    public static string CantDeleteGuildMember => GetText(nameof(CantDeleteGuildMember));

    /// <summary>Gets the text <c>CantEnterEventWithItem</c>.</summary>
    public static string CantEnterEventWithItem => GetText(nameof(CantEnterEventWithItem));

    /// <summary>Gets the text <c>CantEquipItemDuringEvent</c>.</summary>
    public static string CantEquipItemDuringEvent => GetText(nameof(CantEquipItemDuringEvent));

    /// <summary>Gets the text <c>CantResetStatsNotInSafezone</c>.</summary>
    public static string CantResetStatsNotInSafezone => GetText(nameof(CantResetStatsNotInSafezone));

    /// <summary>Gets the text <c>CantResetStatsWithEquippedItems</c>.</summary>
    public static string CantResetStatsWithEquippedItems => GetText(nameof(CantResetStatsWithEquippedItems));

    /// <summary>Gets the text <c>CantResetStatsWithOpenedWindows</c>.</summary>
    public static string CantResetStatsWithOpenedWindows => GetText(nameof(CantResetStatsWithOpenedWindows));

    /// <summary>Gets the text <c>CantResetWithOpenedWindows</c>.</summary>
    public static string CantResetWithOpenedWindows => GetText(nameof(CantResetWithOpenedWindows));

    /// <summary>Gets the text <c>CashShopBoostStarted</c>.</summary>
    public static string CashShopBoostStarted => GetText(nameof(CashShopBoostStarted));

    /// <summary>Gets the text <c>CashShopCharacterClassUnlocked</c>.</summary>
    public static string CashShopCharacterClassUnlocked => GetText(nameof(CashShopCharacterClassUnlocked));

    /// <summary>Gets the text <c>CashShopGiftBlockedAfterTestSpeedUp</c>.</summary>
    public static string CashShopGiftBlockedAfterTestSpeedUp => GetText(nameof(CashShopGiftBlockedAfterTestSpeedUp));

    /// <summary>Gets the text <c>CashShopInventoryExtended</c>.</summary>
    public static string CashShopInventoryExtended => GetText(nameof(CashShopInventoryExtended));

    /// <summary>Gets the text <c>CashShopVaultExtended</c>.</summary>
    public static string CashShopVaultExtended => GetText(nameof(CashShopVaultExtended));

    /// <summary>Gets the text <c>CastleSiegeAtomicSaveRequired</c>.</summary>
    public static string CastleSiegeAtomicSaveRequired => GetText(nameof(CastleSiegeAtomicSaveRequired));

    /// <summary>Gets the text <c>CastleSiegeBeginsAt</c>.</summary>
    public static string CastleSiegeBeginsAt => GetText(nameof(CastleSiegeBeginsAt));

    /// <summary>Gets the text <c>CastleSiegeBeginsSoon</c>.</summary>
    public static string CastleSiegeBeginsSoon => GetText(nameof(CastleSiegeBeginsSoon));

    /// <summary>Gets the text <c>CastleSiegeGuildRegistrationOpen</c>.</summary>
    public static string CastleSiegeGuildRegistrationOpen => GetText(nameof(CastleSiegeGuildRegistrationOpen));

    /// <summary>Gets the text <c>CastleSiegeIsRunning</c>.</summary>
    public static string CastleSiegeIsRunning => GetText(nameof(CastleSiegeIsRunning));

    /// <summary>Gets the text <c>CastleSiegeMarkRegistrationOpen</c>.</summary>
    public static string CastleSiegeMarkRegistrationOpen => GetText(nameof(CastleSiegeMarkRegistrationOpen));

    /// <summary>Gets the text <c>CastleSiegeTalkToGuardsman</c>.</summary>
    public static string CastleSiegeTalkToGuardsman => GetText(nameof(CastleSiegeTalkToGuardsman));

    /// <summary>Gets the text <c>CastleSiegeUnregisterLosesMarks</c>.</summary>
    public static string CastleSiegeUnregisterLosesMarks => GetText(nameof(CastleSiegeUnregisterLosesMarks));

    /// <summary>Gets the text <c>CharacterClassNeedsLevel</c>.</summary>
    public static string CharacterClassNeedsLevel => GetText(nameof(CharacterClassNeedsLevel));

    /// <summary>Gets the text <c>CharacterHasNoStatAttribute</c>.</summary>
    public static string CharacterHasNoStatAttribute => GetText(nameof(CharacterHasNoStatAttribute));

    /// <summary>Gets the text <c>CharacterInfoAccountNameFormat</c>.</summary>
    public static string CharacterInfoAccountNameFormat => GetText(nameof(CharacterInfoAccountNameFormat));

    /// <summary>Gets the text <c>CharacterInfoFormat</c>.</summary>
    public static string CharacterInfoFormat => GetText(nameof(CharacterInfoFormat));

    /// <summary>Gets the text <c>CharacterNameAlreadyExists</c>.</summary>
    public static string CharacterNameAlreadyExists => GetText(nameof(CharacterNameAlreadyExists));

    /// <summary>Gets the text <c>CharacterNameIsRequired</c>.</summary>
    public static string CharacterNameIsRequired => GetText(nameof(CharacterNameIsRequired));

    /// <summary>Gets the text <c>CharacterNameRequired</c>.</summary>
    public static string CharacterNameRequired => GetText(nameof(CharacterNameRequired));

    /// <summary>Gets the text <c>CharacterNotFound</c>.</summary>
    public static string CharacterNotFound => GetText(nameof(CharacterNotFound));

    /// <summary>Gets the text <c>CharacterNotStrongEnoughMessage</c>.</summary>
    public static string CharacterNotStrongEnoughMessage => GetText(nameof(CharacterNotStrongEnoughMessage));

    /// <summary>Gets the text <c>CharacterTooStrongMessage</c>.</summary>
    public static string CharacterTooStrongMessage => GetText(nameof(CharacterTooStrongMessage));

    /// <summary>Gets the text <c>CharacterWithNameAlreadyExists</c>.</summary>
    public static string CharacterWithNameAlreadyExists => GetText(nameof(CharacterWithNameAlreadyExists));

    /// <summary>Gets the text <c>ChatBanMinutesRemaining</c>.</summary>
    public static string ChatBanMinutesRemaining => GetText(nameof(ChatBanMinutesRemaining));

    /// <summary>Gets the text <c>ChatBanRemoved</c>.</summary>
    public static string ChatBanRemoved => GetText(nameof(ChatBanRemoved));

    /// <summary>Gets the text <c>ChatBanSecondsRemaining</c>.</summary>
    public static string ChatBanSecondsRemaining => GetText(nameof(ChatBanSecondsRemaining));

    /// <summary>Gets the text <c>ChatSpamWarning</c>.</summary>
    public static string ChatSpamWarning => GetText(nameof(ChatSpamWarning));

    /// <summary>Gets the text <c>CloseWindowBeforeCommand</c>.</summary>
    public static string CloseWindowBeforeCommand => GetText(nameof(CloseWindowBeforeCommand));

    /// <summary>Gets the text <c>CommandDoesNotExist</c>.</summary>
    public static string CommandDoesNotExist => GetText(nameof(CommandDoesNotExist));

    /// <summary>Gets the text <c>CommandExtensionsArgumentInvalidType</c>.</summary>
    public static string CommandExtensionsArgumentInvalidType => GetText(nameof(CommandExtensionsArgumentInvalidType));

    /// <summary>Gets the text <c>CommandExtensionsInvalidArgumentCount</c>.</summary>
    public static string CommandExtensionsInvalidArgumentCount => GetText(nameof(CommandExtensionsInvalidArgumentCount));

    /// <summary>Gets the text <c>CommandExtensions_RequiredArgumentMissing</c>.</summary>
    public static string CommandExtensions_RequiredArgumentMissing => GetText(nameof(CommandExtensions_RequiredArgumentMissing));

    /// <summary>Gets the text <c>CommandNeedsArguments</c>.</summary>
    public static string CommandNeedsArguments => GetText(nameof(CommandNeedsArguments));

    /// <summary>Gets the text <c>CommandResultPlayerDisconnected</c>.</summary>
    public static string CommandResultPlayerDisconnected => GetText(nameof(CommandResultPlayerDisconnected));

    /// <summary>Gets the text <c>CrywolfAltarCooldown</c>.</summary>
    public static string CrywolfAltarCooldown => GetText(nameof(CrywolfAltarCooldown));

    /// <summary>Gets the text <c>CrywolfAltarNotAvailable</c>.</summary>
    public static string CrywolfAltarNotAvailable => GetText(nameof(CrywolfAltarNotAvailable));

    /// <summary>Gets the text <c>CrywolfAttackStartsInMinutes</c>.</summary>
    public static string CrywolfAttackStartsInMinutes => GetText(nameof(CrywolfAttackStartsInMinutes));

    /// <summary>Gets the text <c>CrywolfAttackStartsInSeconds</c>.</summary>
    public static string CrywolfAttackStartsInSeconds => GetText(nameof(CrywolfAttackStartsInSeconds));

    /// <summary>Gets the text <c>CrywolfBalgassAlive</c>.</summary>
    public static string CrywolfBalgassAlive => GetText(nameof(CrywolfBalgassAlive));

    /// <summary>Gets the text <c>CrywolfBalgassAppeared</c>.</summary>
    public static string CrywolfBalgassAppeared => GetText(nameof(CrywolfBalgassAppeared));

    /// <summary>Gets the text <c>CrywolfBalgassDefeated</c>.</summary>
    public static string CrywolfBalgassDefeated => GetText(nameof(CrywolfBalgassDefeated));

    /// <summary>Gets the text <c>CrywolfBalgassKilled</c>.</summary>
    public static string CrywolfBalgassKilled => GetText(nameof(CrywolfBalgassKilled));

    /// <summary>Gets the text <c>CrywolfBarrierCreated</c>.</summary>
    public static string CrywolfBarrierCreated => GetText(nameof(CrywolfBarrierCreated));

    /// <summary>Gets the text <c>CrywolfBarrierDisappeared</c>.</summary>
    public static string CrywolfBarrierDisappeared => GetText(nameof(CrywolfBarrierDisappeared));

    /// <summary>Gets the text <c>CrywolfBarrierStatus</c>.</summary>
    public static string CrywolfBarrierStatus => GetText(nameof(CrywolfBarrierStatus));

    /// <summary>Gets the text <c>CrywolfBattleOnOtherServer</c>.</summary>
    public static string CrywolfBattleOnOtherServer => GetText(nameof(CrywolfBattleOnOtherServer));

    /// <summary>Gets the text <c>CrywolfContractAttempt</c>.</summary>
    public static string CrywolfContractAttempt => GetText(nameof(CrywolfContractAttempt));

    /// <summary>Gets the text <c>CrywolfContractAttemptInfo</c>.</summary>
    public static string CrywolfContractAttemptInfo => GetText(nameof(CrywolfContractAttemptInfo));

    /// <summary>Gets the text <c>CrywolfContractCancelled</c>.</summary>
    public static string CrywolfContractCancelled => GetText(nameof(CrywolfContractCancelled));

    /// <summary>Gets the text <c>CrywolfContractMounted</c>.</summary>
    public static string CrywolfContractMounted => GetText(nameof(CrywolfContractMounted));

    /// <summary>Gets the text <c>CrywolfContractRequirement</c>.</summary>
    public static string CrywolfContractRequirement => GetText(nameof(CrywolfContractRequirement));

    /// <summary>Gets the text <c>CrywolfContractValid</c>.</summary>
    public static string CrywolfContractValid => GetText(nameof(CrywolfContractValid));

    /// <summary>Gets the text <c>CrywolfContractValidToOthers</c>.</summary>
    public static string CrywolfContractValidToOthers => GetText(nameof(CrywolfContractValidToOthers));

    /// <summary>Gets the text <c>CrywolfContractWrongPosition</c>.</summary>
    public static string CrywolfContractWrongPosition => GetText(nameof(CrywolfContractWrongPosition));

    /// <summary>Gets the text <c>CrywolfContractsStartInMinutes</c>.</summary>
    public static string CrywolfContractsStartInMinutes => GetText(nameof(CrywolfContractsStartInMinutes));

    /// <summary>Gets the text <c>CrywolfContractsStartInSeconds</c>.</summary>
    public static string CrywolfContractsStartInSeconds => GetText(nameof(CrywolfContractsStartInSeconds));

    /// <summary>Gets the text <c>CrywolfCurrentScore</c>.</summary>
    public static string CrywolfCurrentScore => GetText(nameof(CrywolfCurrentScore));

    /// <summary>Gets the text <c>CrywolfDarkElfKilled</c>.</summary>
    public static string CrywolfDarkElfKilled => GetText(nameof(CrywolfDarkElfKilled));

    /// <summary>Gets the text <c>CrywolfDefenseFailed</c>.</summary>
    public static string CrywolfDefenseFailed => GetText(nameof(CrywolfDefenseFailed));

    /// <summary>Gets the text <c>CrywolfDefenseSucceeded</c>.</summary>
    public static string CrywolfDefenseSucceeded => GetText(nameof(CrywolfDefenseSucceeded));

    /// <summary>Gets the text <c>CrywolfNoAltarContracted</c>.</summary>
    public static string CrywolfNoAltarContracted => GetText(nameof(CrywolfNoAltarContracted));

    /// <summary>Gets the text <c>CrywolfNotActive</c>.</summary>
    public static string CrywolfNotActive => GetText(nameof(CrywolfNotActive));

    /// <summary>Gets the text <c>CrywolfNotify1</c>.</summary>
    public static string CrywolfNotify1 => GetText(nameof(CrywolfNotify1));

    /// <summary>Gets the text <c>CrywolfNotify2</c>.</summary>
    public static string CrywolfNotify2 => GetText(nameof(CrywolfNotify2));

    /// <summary>Gets the text <c>CrywolfProceeds</c>.</summary>
    public static string CrywolfProceeds => GetText(nameof(CrywolfProceeds));

    /// <summary>Gets the text <c>CrywolfRankResult</c>.</summary>
    public static string CrywolfRankResult => GetText(nameof(CrywolfRankResult));

    /// <summary>Gets the text <c>CrywolfReady</c>.</summary>
    public static string CrywolfReady => GetText(nameof(CrywolfReady));

    /// <summary>Gets the text <c>CrywolfRunsOnOtherServer</c>.</summary>
    public static string CrywolfRunsOnOtherServer => GetText(nameof(CrywolfRunsOnOtherServer));

    /// <summary>Gets the text <c>CrywolfStart</c>.</summary>
    public static string CrywolfStart => GetText(nameof(CrywolfStart));

    /// <summary>Gets the text <c>CrywolfStatueAttack</c>.</summary>
    public static string CrywolfStatueAttack => GetText(nameof(CrywolfStatueAttack));

    /// <summary>Gets the text <c>DatabaseInterruptedLogInAgain</c>.</summary>
    public static string DatabaseInterruptedLogInAgain => GetText(nameof(DatabaseInterruptedLogInAgain));

    /// <summary>Gets the text <c>DisconnectedByAdmin</c>.</summary>
    public static string DisconnectedByAdmin => GetText(nameof(DisconnectedByAdmin));

    /// <summary>Gets the text <c>DisconnectedByGameMaster</c>.</summary>
    public static string DisconnectedByGameMaster => GetText(nameof(DisconnectedByGameMaster));

    /// <summary>Gets the text <c>DiscordLinkCode</c>.</summary>
    public static string DiscordLinkCode => GetText(nameof(DiscordLinkCode));

    /// <summary>Gets the text <c>DiscordLinkCodeCooldown</c>.</summary>
    public static string DiscordLinkCodeCooldown => GetText(nameof(DiscordLinkCodeCooldown));

    /// <summary>Gets the text <c>DiscordLinked</c>.</summary>
    public static string DiscordLinked => GetText(nameof(DiscordLinked));

    /// <summary>Gets the text <c>DiscordNotLinked</c>.</summary>
    public static string DiscordNotLinked => GetText(nameof(DiscordNotLinked));

    /// <summary>Gets the text <c>DiscordNotifications</c>.</summary>
    public static string DiscordNotifications => GetText(nameof(DiscordNotifications));

    /// <summary>Gets the text <c>DiscordUnlinked</c>.</summary>
    public static string DiscordUnlinked => GetText(nameof(DiscordUnlinked));

    /// <summary>Gets the text <c>DoppelgangerIceWalkerAppeared</c>.</summary>
    public static string DoppelgangerIceWalkerAppeared => GetText(nameof(DoppelgangerIceWalkerAppeared));

    /// <summary>Gets the text <c>DoppelgangerIceWalkerEscaped</c>.</summary>
    public static string DoppelgangerIceWalkerEscaped => GetText(nameof(DoppelgangerIceWalkerEscaped));

    /// <summary>Gets the text <c>DoppelgangerIceWalkerKilled</c>.</summary>
    public static string DoppelgangerIceWalkerKilled => GetText(nameof(DoppelgangerIceWalkerKilled));

    /// <summary>Gets the text <c>DuelBattleBeginsInSecondsFormat</c>.</summary>
    public static string DuelBattleBeginsInSecondsFormat => GetText(nameof(DuelBattleBeginsInSecondsFormat));

    /// <summary>Gets the text <c>DuelChannelIsFull</c>.</summary>
    public static string DuelChannelIsFull => GetText(nameof(DuelChannelIsFull));

    /// <summary>Gets the text <c>DuelRequestMustBeOnSameMap</c>.</summary>
    public static string DuelRequestMustBeOnSameMap => GetText(nameof(DuelRequestMustBeOnSameMap));

    /// <summary>Gets the text <c>DurationMustBeLongerThan0</c>.</summary>
    public static string DurationMustBeLongerThan0 => GetText(nameof(DurationMustBeLongerThan0));

    /// <summary>Gets the text <c>EquipmentHasChangedMessage</c>.</summary>
    public static string EquipmentHasChangedMessage => GetText(nameof(EquipmentHasChangedMessage));

    /// <summary>Gets the text <c>ErrorDuringSendingLetter</c>.</summary>
    public static string ErrorDuringSendingLetter => GetText(nameof(ErrorDuringSendingLetter));

    /// <summary>Gets the text <c>EventMapCreatedOnEntranceWithoutTimetable</c>.</summary>
    public static string EventMapCreatedOnEntranceWithoutTimetable => GetText(nameof(EventMapCreatedOnEntranceWithoutTimetable));

    /// <summary>Gets the text <c>EventNotImplementedYet</c>.</summary>
    public static string EventNotImplementedYet => GetText(nameof(EventNotImplementedYet));

    /// <summary>Gets the text <c>GensBattleZoneMembersOnly</c>.</summary>
    public static string GensBattleZoneMembersOnly => GetText(nameof(GensBattleZoneMembersOnly));

    /// <summary>Gets the text <c>GensContributionGainedFormat</c>.</summary>
    public static string GensContributionGainedFormat => GetText(nameof(GensContributionGainedFormat));

    /// <summary>Gets the text <c>GensContributionLostFormat</c>.</summary>
    public static string GensContributionLostFormat => GetText(nameof(GensContributionLostFormat));

    /// <summary>Gets the text <c>GensKillAbuseLimitFormat</c>.</summary>
    public static string GensKillAbuseLimitFormat => GetText(nameof(GensKillAbuseLimitFormat));

    /// <summary>Gets the text <c>GensKillAbuseWarningFormat</c>.</summary>
    public static string GensKillAbuseWarningFormat => GetText(nameof(GensKillAbuseWarningFormat));

    /// <summary>Gets the text <c>GensNoPartyInBattleZone</c>.</summary>
    public static string GensNoPartyInBattleZone => GetText(nameof(GensNoPartyInBattleZone));

    /// <summary>Gets the text <c>GensNoPartyWithOtherGens</c>.</summary>
    public static string GensNoPartyWithOtherGens => GetText(nameof(GensNoPartyWithOtherGens));

    /// <summary>Gets the text <c>GensPartyLeftInBattleZone</c>.</summary>
    public static string GensPartyLeftInBattleZone => GetText(nameof(GensPartyLeftInBattleZone));

    /// <summary>Gets the text <c>GensRequiredToCreateGuild</c>.</summary>
    public static string GensRequiredToCreateGuild => GetText(nameof(GensRequiredToCreateGuild));

    /// <summary>Gets the text <c>GoblinPointsForPlayTime</c>.</summary>
    public static string GoblinPointsForPlayTime => GetText(nameof(GoblinPointsForPlayTime));

    /// <summary>Gets the text <c>GuildChatMirrored</c>.</summary>
    public static string GuildChatMirrored => GetText(nameof(GuildChatMirrored));

    /// <summary>Gets the text <c>GuildCreationNeedsLevel</c>.</summary>
    public static string GuildCreationNeedsLevel => GetText(nameof(GuildCreationNeedsLevel));

    /// <summary>Gets the text <c>GuildDisconnectResult</c>.</summary>
    public static string GuildDisconnectResult => GetText(nameof(GuildDisconnectResult));

    /// <summary>Gets the text <c>GuildNotFound</c>.</summary>
    public static string GuildNotFound => GetText(nameof(GuildNotFound));

    /// <summary>Gets the text <c>GuildInAllianceCantDisband</c>.</summary>
    public static string GuildInAllianceCantDisband => GetText(nameof(GuildInAllianceCantDisband));

    /// <summary>Gets the text <c>GuildOwnsCastleCantDisband</c>.</summary>
    public static string GuildOwnsCastleCantDisband => GetText(nameof(GuildOwnsCastleCantDisband));

    /// <summary>Gets the text <c>HappyHourEventHasBeenStarted</c>.</summary>
    public static string HappyHourEventHasBeenStarted => GetText(nameof(HappyHourEventHasBeenStarted));

    /// <summary>Gets the text <c>HostUpdateRestartInMinutes</c>.</summary>
    public static string HostUpdateRestartInMinutes => GetText(nameof(HostUpdateRestartInMinutes));

    /// <summary>Gets the text <c>HostUpdateRestartNow</c>.</summary>
    public static string HostUpdateRestartNow => GetText(nameof(HostUpdateRestartNow));

    /// <summary>Gets the text <c>IllusionTempleBattleStartedMessage</c>.</summary>
    public static string IllusionTempleBattleStartedMessage => GetText(nameof(IllusionTempleBattleStartedMessage));

    /// <summary>Gets the text <c>IllusionTempleRelicDroppedFormat</c>.</summary>
    public static string IllusionTempleRelicDroppedFormat => GetText(nameof(IllusionTempleRelicDroppedFormat));

    /// <summary>Gets the text <c>IllusionTempleRelicPickedUpFormat</c>.</summary>
    public static string IllusionTempleRelicPickedUpFormat => GetText(nameof(IllusionTempleRelicPickedUpFormat));

    /// <summary>Gets the text <c>IllusionTempleScoreFormat</c>.</summary>
    public static string IllusionTempleScoreFormat => GetText(nameof(IllusionTempleScoreFormat));

    /// <summary>Gets the text <c>IllusionTempleStatueSpawnedMessage</c>.</summary>
    public static string IllusionTempleStatueSpawnedMessage => GetText(nameof(IllusionTempleStatueSpawnedMessage));

    /// <summary>Gets the text <c>ImperialGuardianLevelTooLow</c>.</summary>
    public static string ImperialGuardianLevelTooLow => GetText(nameof(ImperialGuardianLevelTooLow));

    /// <summary>Gets the text <c>InvalidCharacterLevel</c>.</summary>
    public static string InvalidCharacterLevel => GetText(nameof(InvalidCharacterLevel));

    /// <summary>Gets the text <c>InvalidLevelUpPoints</c>.</summary>
    public static string InvalidLevelUpPoints => GetText(nameof(InvalidLevelUpPoints));

    /// <summary>Gets the text <c>InvalidLostMap</c>.</summary>
    public static string InvalidLostMap => GetText(nameof(InvalidLostMap));

    /// <summary>Gets the text <c>InvalidMasterLevelUpPoints</c>.</summary>
    public static string InvalidMasterLevelUpPoints => GetText(nameof(InvalidMasterLevelUpPoints));

    /// <summary>Gets the text <c>InvalidMerchantId</c>.</summary>
    public static string InvalidMerchantId => GetText(nameof(InvalidMerchantId));

    /// <summary>Gets the text <c>InvalidMoneyAmount</c>.</summary>
    public static string InvalidMoneyAmount => GetText(nameof(InvalidMoneyAmount));

    /// <summary>Gets the text <c>InvalidResetsAmount</c>.</summary>
    public static string InvalidResetsAmount => GetText(nameof(InvalidResetsAmount));

    /// <summary>Gets the text <c>InvalidResetsWithLimits</c>.</summary>
    public static string InvalidResetsWithLimits => GetText(nameof(InvalidResetsWithLimits));

    /// <summary>Gets the text <c>InvalidStatValue</c>.</summary>
    public static string InvalidStatValue => GetText(nameof(InvalidStatValue));

    /// <summary>Gets the text <c>InvalidStatValueRange</c>.</summary>
    public static string InvalidStatValueRange => GetText(nameof(InvalidStatValueRange));

    /// <summary>Gets the text <c>InvasionMonsterDefeated</c>.</summary>
    public static string InvasionMonsterDefeated => GetText(nameof(InvasionMonsterDefeated));

    /// <summary>Gets the text <c>InventoryFull</c>.</summary>
    public static string InventoryFull => GetText(nameof(InventoryFull));

    /// <summary>Gets the text <c>InventoryNotEnoughSpace</c>.</summary>
    public static string InventoryNotEnoughSpace => GetText(nameof(InventoryNotEnoughSpace));

    /// <summary>Gets the text <c>ItemBoxRequiresLevel</c>.</summary>
    public static string ItemBoxRequiresLevel => GetText(nameof(ItemBoxRequiresLevel));

    /// <summary>Gets the text <c>ItemCannotBeDropped</c>.</summary>
    public static string ItemCannotBeDropped => GetText(nameof(ItemCannotBeDropped));

    /// <summary>Gets the text <c>ItemCannotBeRepaired</c>.</summary>
    public static string ItemCannotBeRepaired => GetText(nameof(ItemCannotBeRepaired));

    /// <summary>Gets the text <c>ItemCannotBeSoldInPersonalStore</c>.</summary>
    public static string ItemCannotBeSoldInPersonalStore => GetText(nameof(ItemCannotBeSoldInPersonalStore));

    /// <summary>Gets the text <c>ItemCannotBeSoldToNpc</c>.</summary>
    public static string ItemCannotBeSoldToNpc => GetText(nameof(ItemCannotBeSoldToNpc));

    /// <summary>Gets the text <c>ItemCannotBeStored</c>.</summary>
    public static string ItemCannotBeStored => GetText(nameof(ItemCannotBeStored));

    /// <summary>Gets the text <c>ItemCannotBeTraded</c>.</summary>
    public static string ItemCannotBeTraded => GetText(nameof(ItemCannotBeTraded));

    /// <summary>Gets the text <c>ItemCreatedResult</c>.</summary>
    public static string ItemCreatedResult => GetText(nameof(ItemCreatedResult));

    /// <summary>Gets the text <c>ItemDoesNotBelongToYou</c>.</summary>
    public static string ItemDoesNotBelongToYou => GetText(nameof(ItemDoesNotBelongToYou));

    /// <summary>Gets the text <c>ItemEffectNotFound</c>.</summary>
    public static string ItemEffectNotFound => GetText(nameof(ItemEffectNotFound));

    /// <summary>Gets the text <c>ItemGroupNumberNotExists</c>.</summary>
    public static string ItemGroupNumberNotExists => GetText(nameof(ItemGroupNumberNotExists));

    /// <summary>Gets the text <c>ItemIsBoundToInventoryOfCharacter</c>.</summary>
    public static string ItemIsBoundToInventoryOfCharacter => GetText(nameof(ItemIsBoundToInventoryOfCharacter));

    /// <summary>Gets the text <c>ItemLevelExceeded</c>.</summary>
    public static string ItemLevelExceeded => GetText(nameof(ItemLevelExceeded));

    /// <summary>Gets the text <c>ItemUnknown</c>.</summary>
    public static string ItemUnknown => GetText(nameof(ItemUnknown));

    /// <summary>Gets the text <c>KalimaEntranceNotFound</c>.</summary>
    public static string KalimaEntranceNotFound => GetText(nameof(KalimaEntranceNotFound));

    /// <summary>Gets the text <c>KanturuBarrierOpening</c>.</summary>
    public static string KanturuBarrierOpening => GetText(nameof(KanturuBarrierOpening));

    /// <summary>Gets the text <c>KanturuBothMayaHandsAppeared</c>.</summary>
    public static string KanturuBothMayaHandsAppeared => GetText(nameof(KanturuBothMayaHandsAppeared));

    /// <summary>Gets the text <c>KanturuDefeat</c>.</summary>
    public static string KanturuDefeat => GetText(nameof(KanturuDefeat));

    /// <summary>Gets the text <c>KanturuMayaHandsFallen</c>.</summary>
    public static string KanturuMayaHandsFallen => GetText(nameof(KanturuMayaHandsFallen));

    /// <summary>Gets the text <c>KanturuMayaLeftHandAppeared</c>.</summary>
    public static string KanturuMayaLeftHandAppeared => GetText(nameof(KanturuMayaLeftHandAppeared));

    /// <summary>Gets the text <c>KanturuMayaRightHandAppeared</c>.</summary>
    public static string KanturuMayaRightHandAppeared => GetText(nameof(KanturuMayaRightHandAppeared));

    /// <summary>Gets the text <c>KanturuMayaRises</c>.</summary>
    public static string KanturuMayaRises => GetText(nameof(KanturuMayaRises));

    /// <summary>Gets the text <c>KanturuNightmareAppeared</c>.</summary>
    public static string KanturuNightmareAppeared => GetText(nameof(KanturuNightmareAppeared));

    /// <summary>Gets the text <c>KanturuNightmareGuardiansAppeared</c>.</summary>
    public static string KanturuNightmareGuardiansAppeared => GetText(nameof(KanturuNightmareGuardiansAppeared));

    /// <summary>Gets the text <c>KanturuNightmareTeleport2</c>.</summary>
    public static string KanturuNightmareTeleport2 => GetText(nameof(KanturuNightmareTeleport2));

    /// <summary>Gets the text <c>KanturuNightmareTeleport3</c>.</summary>
    public static string KanturuNightmareTeleport3 => GetText(nameof(KanturuNightmareTeleport3));

    /// <summary>Gets the text <c>KanturuNightmareTeleport4</c>.</summary>
    public static string KanturuNightmareTeleport4 => GetText(nameof(KanturuNightmareTeleport4));

    /// <summary>Gets the text <c>KanturuPhase1Cleared</c>.</summary>
    public static string KanturuPhase1Cleared => GetText(nameof(KanturuPhase1Cleared));

    /// <summary>Gets the text <c>KanturuPhase1Start</c>.</summary>
    public static string KanturuPhase1Start => GetText(nameof(KanturuPhase1Start));

    /// <summary>Gets the text <c>KanturuPhase2Cleared</c>.</summary>
    public static string KanturuPhase2Cleared => GetText(nameof(KanturuPhase2Cleared));

    /// <summary>Gets the text <c>KanturuPhase2Start</c>.</summary>
    public static string KanturuPhase2Start => GetText(nameof(KanturuPhase2Start));

    /// <summary>Gets the text <c>KanturuPhase3Start</c>.</summary>
    public static string KanturuPhase3Start => GetText(nameof(KanturuPhase3Start));

    /// <summary>Gets the text <c>KanturuRequiredItemDestroyed</c>.</summary>
    public static string KanturuRequiredItemDestroyed => GetText(nameof(KanturuRequiredItemDestroyed));

    /// <summary>Gets the text <c>KanturuTowerClosed</c>.</summary>
    public static string KanturuTowerClosed => GetText(nameof(KanturuTowerClosed));

    /// <summary>Gets the text <c>KanturuTowerClosingWarning</c>.</summary>
    public static string KanturuTowerClosingWarning => GetText(nameof(KanturuTowerClosingWarning));

    /// <summary>Gets the text <c>KanturuTowerConquered</c>.</summary>
    public static string KanturuTowerConquered => GetText(nameof(KanturuTowerConquered));

    /// <summary>Gets the text <c>KanturuVictory</c>.</summary>
    public static string KanturuVictory => GetText(nameof(KanturuVictory));

    /// <summary>Gets the text <c>KillAllMonstersFormat</c>.</summary>
    public static string KillAllMonstersFormat => GetText(nameof(KillAllMonstersFormat));

    /// <summary>Gets the text <c>LanguageChanged</c>.</summary>
    public static string LanguageChanged => GetText(nameof(LanguageChanged));

    /// <summary>Gets the text <c>LetterInvalid</c>.</summary>
    public static string LetterInvalid => GetText(nameof(LetterInvalid));

    /// <summary>Gets the text <c>LevelInformation</c>.</summary>
    public static string LevelInformation => GetText(nameof(LevelInformation));

    /// <summary>Gets the text <c>LevelTooLowToEnterMap</c>.</summary>
    public static string LevelTooLowToEnterMap => GetText(nameof(LevelTooLowToEnterMap));

    /// <summary>Gets the text <c>LevelUpCongrats</c>.</summary>
    public static string LevelUpCongrats => GetText(nameof(LevelUpCongrats));

    /// <summary>Gets the text <c>LevelUpPointsInfo</c>.</summary>
    public static string LevelUpPointsInfo => GetText(nameof(LevelUpPointsInfo));

    /// <summary>Gets the text <c>LoginAttemptWarning</c>.</summary>
    public static string LoginAttemptWarning => GetText(nameof(LoginAttemptWarning));

    /// <summary>Gets the text <c>LoginNameRequired</c>.</summary>
    public static string LoginNameRequired => GetText(nameof(LoginNameRequired));

    /// <summary>Gets the text <c>MapIsNotActive</c>.</summary>
    public static string MapIsNotActive => GetText(nameof(MapIsNotActive));

    /// <summary>Gets the text <c>MapNotFound</c>.</summary>
    public static string MapNotFound => GetText(nameof(MapNotFound));

    /// <summary>Gets the text <c>MasterLevelInfo</c>.</summary>
    public static string MasterLevelInfo => GetText(nameof(MasterLevelInfo));

    /// <summary>Gets the text <c>MasterLevelUpCongrats</c>.</summary>
    public static string MasterLevelUpCongrats => GetText(nameof(MasterLevelUpCongrats));

    /// <summary>Gets the text <c>MasterLevelUpPointsInfo</c>.</summary>
    public static string MasterLevelUpPointsInfo => GetText(nameof(MasterLevelUpPointsInfo));

    /// <summary>Gets the text <c>MaximumAttributeValueReachedFormat</c>.</summary>
    public static string MaximumAttributeValueReachedFormat => GetText(nameof(MaximumAttributeValueReachedFormat));

    /// <summary>Gets the text <c>MaximumResetsReached</c>.</summary>
    public static string MaximumResetsReached => GetText(nameof(MaximumResetsReached));

    /// <summary>Gets the text <c>MiniGameCantStartWithLessThanPlayers</c>.</summary>
    public static string MiniGameCantStartWithLessThanPlayers => GetText(nameof(MiniGameCantStartWithLessThanPlayers));

    /// <summary>Gets the text <c>MiniGameCharacterLevelTooHighFormat</c>.</summary>
    public static string MiniGameCharacterLevelTooHighFormat => GetText(nameof(MiniGameCharacterLevelTooHighFormat));

    /// <summary>Gets the text <c>MiniGameCharacterLevelTooLowFormat</c>.</summary>
    public static string MiniGameCharacterLevelTooLowFormat => GetText(nameof(MiniGameCharacterLevelTooLowFormat));

    /// <summary>Gets the text <c>MiniGameEnterFailed</c>.</summary>
    public static string MiniGameEnterFailed => GetText(nameof(MiniGameEnterFailed));

    /// <summary>Gets the text <c>MiniGameEntranceFeeRequiredFormat</c>.</summary>
    public static string MiniGameEntranceFeeRequiredFormat => GetText(nameof(MiniGameEntranceFeeRequiredFormat));

    /// <summary>Gets the text <c>MiniGameForceRestartFormat</c>.</summary>
    public static string MiniGameForceRestartFormat => GetText(nameof(MiniGameForceRestartFormat));

    /// <summary>Gets the text <c>MiniGameForceStartInitiatedFormat</c>.</summary>
    public static string MiniGameForceStartInitiatedFormat => GetText(nameof(MiniGameForceStartInitiatedFormat));

    /// <summary>Gets the text <c>MiniGameForceStartUnavailableFormat</c>.</summary>
    public static string MiniGameForceStartUnavailableFormat => GetText(nameof(MiniGameForceStartUnavailableFormat));

    /// <summary>Gets the text <c>MiniGameNotConfigured</c>.</summary>
    public static string MiniGameNotConfigured => GetText(nameof(MiniGameNotConfigured));

    /// <summary>Gets the text <c>MiniGameNotDuringGuildWar</c>.</summary>
    public static string MiniGameNotDuringGuildWar => GetText(nameof(MiniGameNotDuringGuildWar));

    /// <summary>Gets the text <c>MiniGameNotOpenFormat</c>.</summary>
    public static string MiniGameNotOpenFormat => GetText(nameof(MiniGameNotOpenFormat));

    /// <summary>Gets the text <c>MiniGamePlayerKillersCantEnter</c>.</summary>
    public static string MiniGamePlayerKillersCantEnter => GetText(nameof(MiniGamePlayerKillersCantEnter));

    /// <summary>Gets the text <c>MiniGameStartsInMinutesFormat</c>.</summary>
    public static string MiniGameStartsInMinutesFormat => GetText(nameof(MiniGameStartsInMinutesFormat));

    /// <summary>Gets the text <c>MiniGameTicketRequired</c>.</summary>
    public static string MiniGameTicketRequired => GetText(nameof(MiniGameTicketRequired));

    /// <summary>Gets the text <c>MissingMapRequirement</c>.</summary>
    public static string MissingMapRequirement => GetText(nameof(MissingMapRequirement));

    /// <summary>Gets the text <c>MoneyInfo</c>.</summary>
    public static string MoneyInfo => GetText(nameof(MoneyInfo));

    /// <summary>Gets the text <c>MonsterCreatedByGameMaster</c>.</summary>
    public static string MonsterCreatedByGameMaster => GetText(nameof(MonsterCreatedByGameMaster));

    /// <summary>Gets the text <c>MonsterNotFoundById</c>.</summary>
    public static string MonsterNotFoundById => GetText(nameof(MonsterNotFoundById));

    /// <summary>Gets the text <c>MonsterNotFoundByNumber</c>.</summary>
    public static string MonsterNotFoundByNumber => GetText(nameof(MonsterNotFoundByNumber));

    /// <summary>Gets the text <c>MossGambleDisabled</c>.</summary>
    public static string MossGambleDisabled => GetText(nameof(MossGambleDisabled));

    /// <summary>Gets the text <c>MossGambleWon</c>.</summary>
    public static string MossGambleWon => GetText(nameof(MossGambleWon));

    /// <summary>Gets the text <c>MovedByGameMaster</c>.</summary>
    public static string MovedByGameMaster => GetText(nameof(MovedByGameMaster));

    /// <summary>Gets the text <c>MovedPlayerResult</c>.</summary>
    public static string MovedPlayerResult => GetText(nameof(MovedPlayerResult));

    /// <summary>Gets the text <c>MuHelperAlreadyRunning</c>.</summary>
    public static string MuHelperAlreadyRunning => GetText(nameof(MuHelperAlreadyRunning));

    /// <summary>Gets the text <c>MuHelperCantHandleStatus</c>.</summary>
    public static string MuHelperCantHandleStatus => GetText(nameof(MuHelperCantHandleStatus));

    /// <summary>Gets the text <c>MuHelperIsDisabled</c>.</summary>
    public static string MuHelperIsDisabled => GetText(nameof(MuHelperIsDisabled));

    /// <summary>Gets the text <c>MuHelperMaximumLevel</c>.</summary>
    public static string MuHelperMaximumLevel => GetText(nameof(MuHelperMaximumLevel));

    /// <summary>Gets the text <c>MuHelperMinimumLevel</c>.</summary>
    public static string MuHelperMinimumLevel => GetText(nameof(MuHelperMinimumLevel));

    /// <summary>Gets the text <c>MuHelperRequiresMoney</c>.</summary>
    public static string MuHelperRequiresMoney => GetText(nameof(MuHelperRequiresMoney));

    /// <summary>Gets the text <c>NameRequired</c>.</summary>
    public static string NameRequired => GetText(nameof(NameRequired));

    /// <summary>Gets the text <c>NextResetInfoCompactNoItem</c>.</summary>
    public static string NextResetInfoCompactNoItem => GetText(nameof(NextResetInfoCompactNoItem));

    /// <summary>Gets the text <c>NextResetInfoCompactWithItem</c>.</summary>
    public static string NextResetInfoCompactWithItem => GetText(nameof(NextResetInfoCompactWithItem));

    /// <summary>Gets the text <c>NoDuelDuringGuildWar</c>.</summary>
    public static string NoDuelDuringGuildWar => GetText(nameof(NoDuelDuringGuildWar));

    /// <summary>Gets the text <c>NoDuelDuringMiniGame</c>.</summary>
    public static string NoDuelDuringMiniGame => GetText(nameof(NoDuelDuringMiniGame));

    /// <summary>Gets the text <c>NoDuelDuringSelfDefense</c>.</summary>
    public static string NoDuelDuringSelfDefense => GetText(nameof(NoDuelDuringSelfDefense));

    /// <summary>Gets the text <c>NoDuelWhileBeingPlayerKiller</c>.</summary>
    public static string NoDuelWhileBeingPlayerKiller => GetText(nameof(NoDuelWhileBeingPlayerKiller));

    /// <summary>Gets the text <c>NoDuelWithOpenedNpcDialog</c>.</summary>
    public static string NoDuelWithOpenedNpcDialog => GetText(nameof(NoDuelWithOpenedNpcDialog));

    /// <summary>Gets the text <c>NoDuelWithPlayerKiller</c>.</summary>
    public static string NoDuelWithPlayerKiller => GetText(nameof(NoDuelWithPlayerKiller));

    /// <summary>Gets the text <c>NoDuelWithWrongState</c>.</summary>
    public static string NoDuelWithWrongState => GetText(nameof(NoDuelWithWrongState));

    /// <summary>Gets the text <c>NoItemToRepair</c>.</summary>
    public static string NoItemToRepair => GetText(nameof(NoItemToRepair));

    /// <summary>Gets the text <c>NoKalimaGateInKalima</c>.</summary>
    public static string NoKalimaGateInKalima => GetText(nameof(NoKalimaGateInKalima));

    /// <summary>Gets the text <c>NoKalimaGateInSafezone</c>.</summary>
    public static string NoKalimaGateInSafezone => GetText(nameof(NoKalimaGateInSafezone));

    /// <summary>Gets the text <c>NoKalimaGateOnEventMap</c>.</summary>
    public static string NoKalimaGateOnEventMap => GetText(nameof(NoKalimaGateOnEventMap));

    /// <summary>Gets the text <c>NoWarehouseNpcFound</c>.</summary>
    public static string NoWarehouseNpcFound => GetText(nameof(NoWarehouseNpcFound));

    /// <summary>Gets the text <c>NotEnoughItemsForReset</c>.</summary>
    public static string NotEnoughItemsForReset => GetText(nameof(NotEnoughItemsForReset));

    /// <summary>Gets the text <c>NotEnoughItemsForStatReset</c>.</summary>
    public static string NotEnoughItemsForStatReset => GetText(nameof(NotEnoughItemsForStatReset));

    /// <summary>Gets the text <c>NotEnoughLevelUpPointsAvailable</c>.</summary>
    public static string NotEnoughLevelUpPointsAvailable => GetText(nameof(NotEnoughLevelUpPointsAvailable));

    /// <summary>Gets the text <c>NotEnoughMoney</c>.</summary>
    public static string NotEnoughMoney => GetText(nameof(NotEnoughMoney));

    /// <summary>Gets the text <c>NotEnoughMoneyForReset</c>.</summary>
    public static string NotEnoughMoneyForReset => GetText(nameof(NotEnoughMoneyForReset));

    /// <summary>Gets the text <c>NotEnoughMoneyForStatReset</c>.</summary>
    public static string NotEnoughMoneyForStatReset => GetText(nameof(NotEnoughMoneyForStatReset));

    /// <summary>Gets the text <c>NotEnoughMoneyToEnter</c>.</summary>
    public static string NotEnoughMoneyToEnter => GetText(nameof(NotEnoughMoneyToEnter));

    /// <summary>Gets the text <c>NotEnoughMoneyToProceed</c>.</summary>
    public static string NotEnoughMoneyToProceed => GetText(nameof(NotEnoughMoneyToProceed));

    /// <summary>Gets the text <c>NotEnoughMoneyToRepair</c>.</summary>
    public static string NotEnoughMoneyToRepair => GetText(nameof(NotEnoughMoneyToRepair));

    /// <summary>Gets the text <c>NotEnoughMoneyToSendLetter</c>.</summary>
    public static string NotEnoughMoneyToSendLetter => GetText(nameof(NotEnoughMoneyToSendLetter));

    /// <summary>Gets the text <c>NotEnteredTheGame</c>.</summary>
    public static string NotEnteredTheGame => GetText(nameof(NotEnteredTheGame));

    /// <summary>Gets the text <c>NpcIsNotMerchant</c>.</summary>
    public static string NpcIsNotMerchant => GetText(nameof(NpcIsNotMerchant));

    /// <summary>Gets the text <c>NpcNotFoundById</c>.</summary>
    public static string NpcNotFoundById => GetText(nameof(NpcNotFoundById));

    /// <summary>Gets the text <c>NpcRemovedById</c>.</summary>
    public static string NpcRemovedById => GetText(nameof(NpcRemovedById));

    /// <summary>Gets the text <c>OfflineLevelingAlreadyActive</c>.</summary>
    public static string OfflineLevelingAlreadyActive => GetText(nameof(OfflineLevelingAlreadyActive));

    /// <summary>Gets the text <c>OfflineLevelingDisabled</c>.</summary>
    public static string OfflineLevelingDisabled => GetText(nameof(OfflineLevelingDisabled));

    /// <summary>Gets the text <c>OfflineLevelingFailed</c>.</summary>
    public static string OfflineLevelingFailed => GetText(nameof(OfflineLevelingFailed));

    /// <summary>Gets the text <c>OfflineLevelingInMiniGame</c>.</summary>
    public static string OfflineLevelingInMiniGame => GetText(nameof(OfflineLevelingInMiniGame));

    /// <summary>Gets the text <c>OfflineLevelingMuHelperNotRunning</c>.</summary>
    public static string OfflineLevelingMuHelperNotRunning => GetText(nameof(OfflineLevelingMuHelperNotRunning));

    /// <summary>Gets the text <c>OfflineLevelingMustBeAlive</c>.</summary>
    public static string OfflineLevelingMustBeAlive => GetText(nameof(OfflineLevelingMustBeAlive));

    /// <summary>Gets the text <c>OfflineLevelingNoCharacterSelected</c>.</summary>
    public static string OfflineLevelingNoCharacterSelected => GetText(nameof(OfflineLevelingNoCharacterSelected));

    /// <summary>Gets the text <c>OfflineLevelingNotOnMap</c>.</summary>
    public static string OfflineLevelingNotOnMap => GetText(nameof(OfflineLevelingNotOnMap));

    /// <summary>Gets the text <c>OfflineLevelingStarted</c>.</summary>
    public static string OfflineLevelingStarted => GetText(nameof(OfflineLevelingStarted));

    /// <summary>Gets the text <c>OfflineWhisperPrefix</c>.</summary>
    public static string OfflineWhisperPrefix => GetText(nameof(OfflineWhisperPrefix));

    /// <summary>Gets the text <c>OfflineWhisperReceiverFull</c>.</summary>
    public static string OfflineWhisperReceiverFull => GetText(nameof(OfflineWhisperReceiverFull));

    /// <summary>Gets the text <c>OfflineWhisperStored</c>.</summary>
    public static string OfflineWhisperStored => GetText(nameof(OfflineWhisperStored));

    /// <summary>Gets the text <c>OnlineCountInfo</c>.</summary>
    public static string OnlineCountInfo => GetText(nameof(OnlineCountInfo));

    /// <summary>Gets the text <c>OpenStorePlayerNotFound</c>.</summary>
    public static string OpenStorePlayerNotFound => GetText(nameof(OpenStorePlayerNotFound));

    /// <summary>Gets the text <c>OtherPlayerAlreadyInDuel</c>.</summary>
    public static string OtherPlayerAlreadyInDuel => GetText(nameof(OtherPlayerAlreadyInDuel));

    /// <summary>Gets the text <c>PartyNotPossibleDuringEvent</c>.</summary>
    public static string PartyNotPossibleDuringEvent => GetText(nameof(PartyNotPossibleDuringEvent));

    /// <summary>Gets the text <c>PentagramReloadPage</c>.</summary>
    public static string PentagramReloadPage => GetText(nameof(PentagramReloadPage));

    /// <summary>Gets the text <c>PickupLimitReached</c>.</summary>
    public static string PickupLimitReached => GetText(nameof(PickupLimitReached));

    /// <summary>Gets the text <c>PkClearCommandOnlyForGameMasters</c>.</summary>
    public static string PkClearCommandOnlyForGameMasters => GetText(nameof(PkClearCommandOnlyForGameMasters));

    /// <summary>Gets the text <c>PkClearOnlyClearOwnPk</c>.</summary>
    public static string PkClearOnlyClearOwnPk => GetText(nameof(PkClearOnlyClearOwnPk));

    /// <summary>Gets the text <c>PkClearTargetNotPlayerKiller</c>.</summary>
    public static string PkClearTargetNotPlayerKiller => GetText(nameof(PkClearTargetNotPlayerKiller));

    /// <summary>Gets the text <c>PkClearYouAreNotPlayerKiller</c>.</summary>
    public static string PkClearYouAreNotPlayerKiller => GetText(nameof(PkClearYouAreNotPlayerKiller));

    /// <summary>Gets the text <c>PkClearedResult</c>.</summary>
    public static string PkClearedResult => GetText(nameof(PkClearedResult));

    /// <summary>Gets the text <c>PkStatusClearedByGameMaster</c>.</summary>
    public static string PkStatusClearedByGameMaster => GetText(nameof(PkStatusClearedByGameMaster));

    /// <summary>Gets the text <c>PlayerEnteredGameMessage</c>.</summary>
    public static string PlayerEnteredGameMessage => GetText(nameof(PlayerEnteredGameMessage));

    /// <summary>Gets the text <c>PlayerIsAlreadyInParty</c>.</summary>
    public static string PlayerIsAlreadyInParty => GetText(nameof(PlayerIsAlreadyInParty));

    /// <summary>Gets the text <c>PlayerNotAcceptingRequestsFormat</c>.</summary>
    public static string PlayerNotAcceptingRequestsFormat => GetText(nameof(PlayerNotAcceptingRequestsFormat));

    /// <summary>Gets the text <c>PlayerKillCountMustBePositive</c>.</summary>
    public static string PlayerKillCountMustBePositive => GetText(nameof(PlayerKillCountMustBePositive));

    /// <summary>Gets the text <c>PlayerKillLevelRangeError</c>.</summary>
    public static string PlayerKillLevelRangeError => GetText(nameof(PlayerKillLevelRangeError));

    /// <summary>Gets the text <c>PlayerKillStateChangeResult</c>.</summary>
    public static string PlayerKillStateChangeResult => GetText(nameof(PlayerKillStateChangeResult));

    /// <summary>Gets the text <c>PlayerKillersCantUseNpcShops</c>.</summary>
    public static string PlayerKillersCantUseNpcShops => GetText(nameof(PlayerKillersCantUseNpcShops));

    /// <summary>Gets the text <c>PlayerNamesDontMatch</c>.</summary>
    public static string PlayerNamesDontMatch => GetText(nameof(PlayerNamesDontMatch));

    /// <summary>Gets the text <c>PlayerShopCloseToChangePrices</c>.</summary>
    public static string PlayerShopCloseToChangePrices => GetText(nameof(PlayerShopCloseToChangePrices));

    /// <summary>Gets the text <c>PlayerShopCoinsPaid</c>.</summary>
    public static string PlayerShopCoinsPaid => GetText(nameof(PlayerShopCoinsPaid));

    /// <summary>Gets the text <c>PlayerShopCoinsReceived</c>.</summary>
    public static string PlayerShopCoinsReceived => GetText(nameof(PlayerShopCoinsReceived));

    /// <summary>Gets the text <c>PlayerShopCurrencyNotAllowed</c>.</summary>
    public static string PlayerShopCurrencyNotAllowed => GetText(nameof(PlayerShopCurrencyNotAllowed));

    /// <summary>Gets the text <c>PlayerShopIsEmpty</c>.</summary>
    public static string PlayerShopIsEmpty => GetText(nameof(PlayerShopIsEmpty));

    /// <summary>Gets the text <c>PlayerShopItemPriceNotPayableExactly</c>.</summary>
    public static string PlayerShopItemPriceNotPayableExactly => GetText(nameof(PlayerShopItemPriceNotPayableExactly));

    /// <summary>Gets the text <c>PlayerShopNotEnoughCurrency</c>.</summary>
    public static string PlayerShopNotEnoughCurrency => GetText(nameof(PlayerShopNotEnoughCurrency));

    /// <summary>Gets the text <c>PlayerShopPriceCommandUsage</c>.</summary>
    public static string PlayerShopPriceCommandUsage => GetText(nameof(PlayerShopPriceCommandUsage));

    /// <summary>Gets the text <c>PlayerShopPriceItemNotFound</c>.</summary>
    public static string PlayerShopPriceItemNotFound => GetText(nameof(PlayerShopPriceItemNotFound));

    /// <summary>Gets the text <c>PlayerShopPriceLevelTooLow</c>.</summary>
    public static string PlayerShopPriceLevelTooLow => GetText(nameof(PlayerShopPriceLevelTooLow));

    /// <summary>Gets the text <c>PlayerShopPriceListEntry</c>.</summary>
    public static string PlayerShopPriceListEntry => GetText(nameof(PlayerShopPriceListEntry));

    /// <summary>Gets the text <c>PlayerShopPriceListEntryWithoutPrice</c>.</summary>
    public static string PlayerShopPriceListEntryWithoutPrice => GetText(nameof(PlayerShopPriceListEntryWithoutPrice));

    /// <summary>Gets the text <c>PlayerShopPriceRemoved</c>.</summary>
    public static string PlayerShopPriceRemoved => GetText(nameof(PlayerShopPriceRemoved));

    /// <summary>Gets the text <c>PlayerShopPriceSet</c>.</summary>
    public static string PlayerShopPriceSet => GetText(nameof(PlayerShopPriceSet));

    /// <summary>Gets the text <c>PlayerShopPriceTooHigh</c>.</summary>
    public static string PlayerShopPriceTooHigh => GetText(nameof(PlayerShopPriceTooHigh));

    /// <summary>Gets the text <c>PlayerShopUnknownCurrency</c>.</summary>
    public static string PlayerShopUnknownCurrency => GetText(nameof(PlayerShopUnknownCurrency));

    /// <summary>Gets the text <c>PlayerStoreNotOpen</c>.</summary>
    public static string PlayerStoreNotOpen => GetText(nameof(PlayerStoreNotOpen));

    /// <summary>Gets the text <c>RaklionBattleFailed</c>.</summary>
    public static string RaklionBattleFailed => GetText(nameof(RaklionBattleFailed));

    /// <summary>Gets the text <c>RaklionDurationHoursMinutes</c>.</summary>
    public static string RaklionDurationHoursMinutes => GetText(nameof(RaklionDurationHoursMinutes));

    /// <summary>Gets the text <c>RaklionDurationMinutes</c>.</summary>
    public static string RaklionDurationMinutes => GetText(nameof(RaklionDurationMinutes));

    /// <summary>Gets the text <c>RaklionHatcheryClosed</c>.</summary>
    public static string RaklionHatcheryClosed => GetText(nameof(RaklionHatcheryClosed));

    /// <summary>Gets the text <c>RaklionHatcheryIsClosed</c>.</summary>
    public static string RaklionHatcheryIsClosed => GetText(nameof(RaklionHatcheryIsClosed));

    /// <summary>Gets the text <c>RaklionHatcheryOpened</c>.</summary>
    public static string RaklionHatcheryOpened => GetText(nameof(RaklionHatcheryOpened));

    /// <summary>Gets the text <c>RaklionHatcheryOpensIn</c>.</summary>
    public static string RaklionHatcheryOpensIn => GetText(nameof(RaklionHatcheryOpensIn));

    /// <summary>Gets the text <c>RaklionSelupanAppeared</c>.</summary>
    public static string RaklionSelupanAppeared => GetText(nameof(RaklionSelupanAppeared));

    /// <summary>Gets the text <c>RaklionSelupanDefeated</c>.</summary>
    public static string RaklionSelupanDefeated => GetText(nameof(RaklionSelupanDefeated));

    /// <summary>Gets the text <c>QuestItemNotNeeded</c>.</summary>
    public static string QuestItemNotNeeded => GetText(nameof(QuestItemNotNeeded));

    /// <summary>Gets the text <c>RequestedLanguageNotFound</c>.</summary>
    public static string RequestedLanguageNotFound => GetText(nameof(RequestedLanguageNotFound));

    /// <summary>Gets the text <c>RequestedPlayerForParty</c>.</summary>
    public static string RequestedPlayerForParty => GetText(nameof(RequestedPlayerForParty));

    /// <summary>Gets the text <c>RequiredArgumentNotUsed</c>.</summary>
    public static string RequiredArgumentNotUsed => GetText(nameof(RequiredArgumentNotUsed));

    /// <summary>Gets the text <c>RequiredLevelForReset</c>.</summary>
    public static string RequiredLevelForReset => GetText(nameof(RequiredLevelForReset));

    /// <summary>Gets the text <c>RequiredLevelForStatReset</c>.</summary>
    public static string RequiredLevelForStatReset => GetText(nameof(RequiredLevelForStatReset));

    /// <summary>Gets the text <c>ResetNotConfigured</c>.</summary>
    public static string ResetNotConfigured => GetText(nameof(ResetNotConfigured));

    /// <summary>Gets the text <c>ResetNotEnabled</c>.</summary>
    public static string ResetNotEnabled => GetText(nameof(ResetNotEnabled));

    /// <summary>Gets the text <c>ResetSystemInactive</c>.</summary>
    public static string ResetSystemInactive => GetText(nameof(ResetSystemInactive));

    /// <summary>Gets the text <c>ResetsInfo</c>.</summary>
    public static string ResetsInfo => GetText(nameof(ResetsInfo));

    /// <summary>Gets the text <c>SelectedItemIsNotStackedJewel</c>.</summary>
    public static string SelectedItemIsNotStackedJewel => GetText(nameof(SelectedItemIsNotStackedJewel));

    /// <summary>Gets the text <c>SelfDefenseDiminishesFormat</c>.</summary>
    public static string SelfDefenseDiminishesFormat => GetText(nameof(SelfDefenseDiminishesFormat));

    /// <summary>Gets the text <c>SelfDefenseInitiatedFormat</c>.</summary>
    public static string SelfDefenseInitiatedFormat => GetText(nameof(SelfDefenseInitiatedFormat));

    /// <summary>Gets the text <c>SellerInventoryFull</c>.</summary>
    public static string SellerInventoryFull => GetText(nameof(SellerInventoryFull));

    /// <summary>Gets the text <c>SetLevelResult</c>.</summary>
    public static string SetLevelResult => GetText(nameof(SetLevelResult));

    /// <summary>Gets the text <c>SetLevelUpPointsResult</c>.</summary>
    public static string SetLevelUpPointsResult => GetText(nameof(SetLevelUpPointsResult));

    /// <summary>Gets the text <c>SetMasterLevelResult</c>.</summary>
    public static string SetMasterLevelResult => GetText(nameof(SetMasterLevelResult));

    /// <summary>Gets the text <c>SetMasterLevelUpPointsResult</c>.</summary>
    public static string SetMasterLevelUpPointsResult => GetText(nameof(SetMasterLevelUpPointsResult));

    /// <summary>Gets the text <c>SetMoneyResult</c>.</summary>
    public static string SetMoneyResult => GetText(nameof(SetMoneyResult));

    /// <summary>Gets the text <c>SetResetsResult</c>.</summary>
    public static string SetResetsResult => GetText(nameof(SetResetsResult));

    /// <summary>Gets the text <c>SetStatResult</c>.</summary>
    public static string SetStatResult => GetText(nameof(SetStatResult));

    /// <summary>Gets the text <c>ShopCurrencyGoblinPoints</c>.</summary>
    public static string ShopCurrencyGoblinPoints => GetText(nameof(ShopCurrencyGoblinPoints));

    /// <summary>Gets the text <c>ShopCurrencyWCoinC</c>.</summary>
    public static string ShopCurrencyWCoinC => GetText(nameof(ShopCurrencyWCoinC));

    /// <summary>Gets the text <c>ShopCurrencyWCoinP</c>.</summary>
    public static string ShopCurrencyWCoinP => GetText(nameof(ShopCurrencyWCoinP));

    /// <summary>Gets the text <c>ShopCurrencyZen</c>.</summary>
    public static string ShopCurrencyZen => GetText(nameof(ShopCurrencyZen));

    /// <summary>Gets the text <c>SkillLearned</c>.</summary>
    public static string SkillLearned => GetText(nameof(SkillLearned));

    /// <summary>Gets the text <c>SkipWaitAnnouncedFormat</c>.</summary>
    public static string SkipWaitAnnouncedFormat => GetText(nameof(SkipWaitAnnouncedFormat));

    /// <summary>Gets the text <c>SkipWaitNotInMiniGame</c>.</summary>
    public static string SkipWaitNotInMiniGame => GetText(nameof(SkipWaitNotInMiniGame));

    /// <summary>Gets the text <c>SkipWaitNothingToSkip</c>.</summary>
    public static string SkipWaitNothingToSkip => GetText(nameof(SkipWaitNothingToSkip));

    /// <summary>Gets the text <c>SkipWaitRequested</c>.</summary>
    public static string SkipWaitRequested => GetText(nameof(SkipWaitRequested));

    /// <summary>Gets the text <c>SpeedHackWarning</c>.</summary>
    public static string SpeedHackWarning => GetText(nameof(SpeedHackWarning));

    /// <summary>Gets the text <c>StackedJewelNotFound</c>.</summary>
    public static string StackedJewelNotFound => GetText(nameof(StackedJewelNotFound));

    /// <summary>Gets the text <c>StatPointInfo</c>.</summary>
    public static string StatPointInfo => GetText(nameof(StatPointInfo));

    /// <summary>Gets the text <c>StatResetChatCommandDisabled</c>.</summary>
    public static string StatResetChatCommandDisabled => GetText(nameof(StatResetChatCommandDisabled));

    /// <summary>Gets the text <c>StatResetNotConfigured</c>.</summary>
    public static string StatResetNotConfigured => GetText(nameof(StatResetNotConfigured));

    /// <summary>Gets the text <c>StatResetNotEnabled</c>.</summary>
    public static string StatResetNotEnabled => GetText(nameof(StatResetNotEnabled));

    /// <summary>Gets the text <c>StatsResetSuccessfully</c>.</summary>
    public static string StatsResetSuccessfully => GetText(nameof(StatsResetSuccessfully));

    /// <summary>Gets the text <c>SummonPartyCanceled</c>.</summary>
    public static string SummonPartyCanceled => GetText(nameof(SummonPartyCanceled));

    /// <summary>Gets the text <c>SummonPartyCountdownFormat</c>.</summary>
    public static string SummonPartyCountdownFormat => GetText(nameof(SummonPartyCountdownFormat));

    /// <summary>Gets the text <c>TalkingNotImplementedFormat</c>.</summary>
    public static string TalkingNotImplementedFormat => GetText(nameof(TalkingNotImplementedFormat));

    /// <summary>Gets the text <c>TemporaryBanByGameMaster</c>.</summary>
    public static string TemporaryBanByGameMaster => GetText(nameof(TemporaryBanByGameMaster));

    /// <summary>Gets the text <c>TheVaultIsLocked</c>.</summary>
    public static string TheVaultIsLocked => GetText(nameof(TheVaultIsLocked));

    /// <summary>Gets the text <c>TradeMoneyExceedsMaximum</c>.</summary>
    public static string TradeMoneyExceedsMaximum => GetText(nameof(TradeMoneyExceedsMaximum));

    /// <summary>Gets the text <c>TradePartnerNotFound</c>.</summary>
    public static string TradePartnerNotFound => GetText(nameof(TradePartnerNotFound));

    /// <summary>Gets the text <c>UnbanAccountOfCharacterResult</c>.</summary>
    public static string UnbanAccountOfCharacterResult => GetText(nameof(UnbanAccountOfCharacterResult));

    /// <summary>Gets the text <c>UnbanAccountResult</c>.</summary>
    public static string UnbanAccountResult => GetText(nameof(UnbanAccountResult));

    /// <summary>Gets the text <c>UncheckTradeAcceptButtonFirst</c>.</summary>
    public static string UncheckTradeAcceptButtonFirst => GetText(nameof(UncheckTradeAcceptButtonFirst));

    /// <summary>Gets the text <c>UndefinedGateNpc</c>.</summary>
    public static string UndefinedGateNpc => GetText(nameof(UndefinedGateNpc));

    /// <summary>Gets the text <c>UnexpectedErrorDuringClosingTrade</c>.</summary>
    public static string UnexpectedErrorDuringClosingTrade => GetText(nameof(UnexpectedErrorDuringClosingTrade));

    /// <summary>Gets the text <c>UnknownAttribute</c>.</summary>
    public static string UnknownAttribute => GetText(nameof(UnknownAttribute));

    /// <summary>Gets the text <c>UnknownWarpIndex</c>.</summary>
    public static string UnknownWarpIndex => GetText(nameof(UnknownWarpIndex));

    /// <summary>Gets the text <c>UsingThisItemNotImplemented</c>.</summary>
    public static string UsingThisItemNotImplemented => GetText(nameof(UsingThisItemNotImplemented));

    /// <summary>Gets the text <c>VipActiveNotice</c>.</summary>
    public static string VipActiveNotice => GetText(nameof(VipActiveNotice));

    /// <summary>Gets the text <c>VipExpiringNotice</c>.</summary>
    public static string VipExpiringNotice => GetText(nameof(VipExpiringNotice));

    /// <summary>Gets the text <c>FindTheGmAlreadyFinished</c>.</summary>
    public static string FindTheGmAlreadyFinished => GetText(nameof(FindTheGmAlreadyFinished));

    /// <summary>Gets the text <c>FindTheGmAlreadyWon</c>.</summary>
    public static string FindTheGmAlreadyWon => GetText(nameof(FindTheGmAlreadyWon));

    /// <summary>Gets the text <c>FindTheGmDefaultEndMessage</c>.</summary>
    public static string FindTheGmDefaultEndMessage => GetText(nameof(FindTheGmDefaultEndMessage));

    /// <summary>Gets the text <c>FindTheGmDefaultStartMessage</c>.</summary>
    public static string FindTheGmDefaultStartMessage => GetText(nameof(FindTheGmDefaultStartMessage));

    /// <summary>Gets the text <c>FindTheGmRewardReceived</c>.</summary>
    public static string FindTheGmRewardReceived => GetText(nameof(FindTheGmRewardReceived));

    /// <summary>Gets the text <c>FindTheGmWinnerBroadcast</c>.</summary>
    public static string FindTheGmWinnerBroadcast => GetText(nameof(FindTheGmWinnerBroadcast));

    /// <summary>Gets the text <c>FindTheGmZenCapped</c>.</summary>
    public static string FindTheGmZenCapped => GetText(nameof(FindTheGmZenCapped));

    /// <summary>Gets the text <c>WhisperReceiverNotInGame</c>.</summary>
    public static string WhisperReceiverNotInGame => GetText(nameof(WhisperReceiverNotInGame));

    /// <summary>Gets the text <c>WorldChatMessage</c>.</summary>
    public static string WorldChatMessage => GetText(nameof(WorldChatMessage));

    /// <summary>Gets the text <c>WrongSecurityCode</c>.</summary>
    public static string WrongSecurityCode => GetText(nameof(WrongSecurityCode));

    /// <summary>Gets the text <c>YouAreChatBanned</c>.</summary>
    public static string YouAreChatBanned => GetText(nameof(YouAreChatBanned));

    /// <summary>Gets the text <c>YouAreNotPartyMaster</c>.</summary>
    public static string YouAreNotPartyMaster => GetText(nameof(YouAreNotPartyMaster));

    /// <summary>Gets the text <c>YouCantWearThisItem</c>.</summary>
    public static string YouCantWearThisItem => GetText(nameof(YouCantWearThisItem));

    /// <summary>Gets the text <c>YouGotKilledBy</c>.</summary>
    public static string YouGotKilledBy => GetText(nameof(YouGotKilledBy));

    /// <summary>Gets the text <c>YouLackOfJewels</c>.</summary>
    public static string YouLackOfJewels => GetText(nameof(YouLackOfJewels));

    /// <summary>Gets the text <c>ServerAnnouncementsDefaultMessage</c>.</summary>
    public static string ServerAnnouncementsDefaultMessage => GetText(nameof(ServerAnnouncementsDefaultMessage));

    /// <summary>Gets the text <c>OfflineTradeDeniedCoinCurrenciesNotAllowed</c>.</summary>
    public static string OfflineTradeDeniedCoinCurrenciesNotAllowed => GetText(nameof(OfflineTradeDeniedCoinCurrenciesNotAllowed));

    /// <summary>Gets the text <c>OfflineTradeDeniedDisabled</c>.</summary>
    public static string OfflineTradeDeniedDisabled => GetText(nameof(OfflineTradeDeniedDisabled));

    /// <summary>Gets the text <c>OfflineTradeDeniedInMiniGame</c>.</summary>
    public static string OfflineTradeDeniedInMiniGame => GetText(nameof(OfflineTradeDeniedInMiniGame));

    /// <summary>Gets the text <c>OfflineTradeDeniedLevelTooLow</c>.</summary>
    public static string OfflineTradeDeniedLevelTooLow => GetText(nameof(OfflineTradeDeniedLevelTooLow));

    /// <summary>Gets the text <c>OfflineTradeDeniedNotAllowed</c>.</summary>
    public static string OfflineTradeDeniedNotAllowed => GetText(nameof(OfflineTradeDeniedNotAllowed));

    /// <summary>Gets the text <c>OfflineTradeDeniedNotEnoughZen</c>.</summary>
    public static string OfflineTradeDeniedNotEnoughZen => GetText(nameof(OfflineTradeDeniedNotEnoughZen));

    /// <summary>Gets the text <c>OfflineTradeDeniedNotInSafeZone</c>.</summary>
    public static string OfflineTradeDeniedNotInSafeZone => GetText(nameof(OfflineTradeDeniedNotInSafeZone));

    /// <summary>Gets the text <c>OfflineTradeDeniedStoreEmpty</c>.</summary>
    public static string OfflineTradeDeniedStoreEmpty => GetText(nameof(OfflineTradeDeniedStoreEmpty));

    /// <summary>Gets the text <c>OfflineTradeDeniedStoreNotOpen</c>.</summary>
    public static string OfflineTradeDeniedStoreNotOpen => GetText(nameof(OfflineTradeDeniedStoreNotOpen));

    /// <summary>Gets the text <c>OfflineTradeFailed</c>.</summary>
    public static string OfflineTradeFailed => GetText(nameof(OfflineTradeFailed));

    /// <summary>Gets the text <c>OfflineTradeStarted</c>.</summary>
    public static string OfflineTradeStarted => GetText(nameof(OfflineTradeStarted));

    /// <summary>Gets the text <c>PersonalStoreHarmonyNotAllowed</c>.</summary>
    public static string PersonalStoreHarmonyNotAllowed => GetText(nameof(PersonalStoreHarmonyNotAllowed));

    /// <summary>Gets the text <c>PersonalStoreItemNotPriced</c>.</summary>
    public static string PersonalStoreItemNotPriced => GetText(nameof(PersonalStoreItemNotPriced));

    /// <summary>Gets the text <c>PersonalStoreMinimumLevel</c>.</summary>
    public static string PersonalStoreMinimumLevel => GetText(nameof(PersonalStoreMinimumLevel));

    /// <summary>Gets the text <c>PurchasedBoostIsActive</c>.</summary>
    public static string PurchasedBoostIsActive => GetText(nameof(PurchasedBoostIsActive));

    /// <summary>Gets the text <c>TimeLimitedItemEnded</c>.</summary>
    public static string TimeLimitedItemEnded => GetText(nameof(TimeLimitedItemEnded));

    /// <summary>Gets the text <c>YourChatBanRemovedByGameMaster</c>.</summary>
    public static string YourChatBanRemovedByGameMaster => GetText(nameof(YourChatBanRemovedByGameMaster));

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}
