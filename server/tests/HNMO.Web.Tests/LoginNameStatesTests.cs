// <copyright file="LoginNameStatesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.LoginNames;

/// <summary>
/// The list of the places with a login name (i404) against the states and data classes in the code: who adds a state or a
/// property with a login name has to decide what a change of the login name does with it.
/// </summary>
[TestFixture]
public sealed partial class LoginNameStatesTests
{
    /// <summary>The data class of each state with login names; <c>[]</c> for a list of it.</summary>
    private static readonly Dictionary<string, string> DataClasses = new()
    {
        ["accountSafety"] = "AccountSafetyStoreData",
        ["accountSafety.account"] = "SafetyAccountRecord",
        ["accounts.softDelete"] = "AccountDeletionStore+DeletedAccountRecord",
        ["activityLog.entry"] = "ActivityLogEntry",
        ["antiCheatAudit"] = "AntiCheatViolationEntry[]",
        ["antiCheatPlayFlags"] = "AntiCheatPlayFlagEntry[]",
        ["arena"] = "ArenaStoreData",
        ["bankTopUpPaid"] = "BankPaidEntry[]",
        ["bankTopUpParked"] = "BankTopUpParkedTransfer[]",
        ["bankTopUpReceipts"] = "BankTopUpTransferReceipt[]",
        ["bankTopUpUnverified"] = "BankTopUpPending[]",
        ["bankTopUps"] = "BankTopUpPending[]",
        ["bugReports"] = "BugReportStoreData",
        ["combiningLeftovers"] = "CombiningLeftoversStoreData",
        ["community"] = "CommunityStoreData",
        ["community.account"] = "CommunityAccountState",
        ["community.entry"] = "CommunityEventEntry",
        ["community.owed"] = "CommunityOwedReward[]",
        ["duplicateItems"] = "DuplicateItemsData",
        ["economy.dailySnapshot"] = "EconomyDailySnapshot",
        ["escrow"] = "EscrowStoreData",
        ["giftCodes"] = "GiftCodeStoreData",
        ["giftCodes.owed"] = "GiftCodeOwedReward[]",
        ["gm.permissions"] = "GmAssignment",
        ["gmManager"] = "GmPermissionStore+StoredState",
        ["itemMarket"] = "MarketStoreData",
        ["jewelBank"] = "JewelBankStoreData",
        ["liveViewAlerts"] = "LiveAlertSubscription[]",
        ["liveViewHistory"] = "LiveCharacterHistoryEntry",
        ["luckyNumber"] = "LuckyNumberStoreData",
        ["marriage"] = "MarriageStoreData",
        ["missions"] = "MissionStoreData",
        ["missions.account"] = "MissionAccountState",
        ["missions.char"] = "MissionCharacterState",
        ["moderation.ban"] = "BanRecord",
        ["mountChain"] = "MountChainStoreData",
        ["onboarding"] = "OnboardingStoreData",
        ["onboarding.char"] = "OnboardingCharacterState",
        ["onboarding.owed"] = "OnboardingOwedReward[]",
        ["playerStore.pendingSale"] = "PendingPlayerStoreSale",
        ["resets"] = "ResetStoreData",
        ["resets.char"] = "ResetCharacterRecord",
        ["s6Events"] = "S6EventsState",
        ["s9Events"] = "SeasonNineEventsState",
        ["storage.overflow.notices"] = "StorageOverflowNotice[]",
        ["topRaces"] = "TopRaceStoreData",
        ["topRaces.run"] = "TopRaceRun",
        ["topUpMilestones"] = "TopUpMilestoneStoreData",
        ["unpaidCoinGrants"] = "UnpaidCoinGrant[]",
        ["vip"] = "VipState",
        ["worldBosses"] = "WorldBossStoreData",
        ["worldBosses.owed"] = "WorldBossOwedReward[]",
    };

    /// <summary>States whose rows have their login name in the key only, or a plain value.</summary>
    private static readonly string[] WithoutDataClass =
    [
        "accountSafety.login", "accounts.lastLogin", "accounts.purgedTombstones", "giftCodes.claims", "giftCodes.wrongTries", "itemStacks.account",
        "multiVault.account", "multiVault.storage", "onboarding.account", "onboarding.claim", "playerInspect.hideEquipment.account", "playerInspect.hideEquipment.char", "storage.overflow.corrupt", "storage.overflow.items",
        "websiteTracker.optOut",
    ];

    /// <summary>References with an id of a character, an order or a bank inside, never a login name.</summary>
    private static readonly string[] ReferencesWithoutLoginNames =
    [
        "s6Events", "bankTopUpPaid", "bankTopUpParked", "bankTopUpReceipts", "bankTopUpUnverified", "bankTopUps", "escrow", "itemMarket", "mountChain", "onboarding",
        "onboarding.owed", "playerStore.pendingSale", "topRaces", "topUpMilestones", "worldBosses", "worldBosses.owed",
    ];

    /// <summary>Dictionaries by something else: a character, a guild, an event, an id, a kind.</summary>
    private static readonly string[] OtherKeys =
    [
        "arena: GUILDS.{}", "combiningLeftovers: OWED.{}", "community: PAIDDISCORDUSERS.{}", "community: ENTRIES.{}", "community: OWED.{}",
        "escrow: CONTRACTS[].LAPSEDBUYERS.{}", "escrow: CUMULATIVEFEETOTALS.{}", "giftCodes: USES.{}", "giftCodes: CLAIMS.{}", "giftCodes: USEDBATCHCODES.{}", "giftCodes: OWED.{}",
        "gmManager: ASSIGNMENTS.{}", "jewelBank: ACCOUNTS.*.{}", "marriage: REMARRYCOOLDOWNUNTILUTC.{}", "missions: CHARACTERS.{}",
        "missions: CHARACTERS.*.DAILY.{}", "missions: CHARACTERS.*.WEEKLY.{}", "missions.char: DAILY.{}", "missions.char: WEEKLY.{}",
        "mountChain: ACCOUNTS.*.UNLOCKED.{}", "mountChain: OWED.{}", "onboarding: CHARACTERS.{}", "onboarding: OWED.{}", "resets: CHARACTERS.{}",
        "resets: MONTHS.{}", "resets: MONTHS.*.{}", "s6Events: LASTXMASGIFTUTCBYCHARACTER.{}", "s6Events: MISSEDSLOTS.{}", "s6Events: MURUMMYGAMES.{}",
        "s9Events: LASTSLOTBYEVENT.{}", "s9Events: MISSEDSLOTS.{}",
        "topRaces: RUNS.{}", "topRaces: RUNS.*.ENTRIES.{}", "topRaces: SEEN.{}", "topRaces: OWED.{}", "topRaces.run: ENTRIES.{}", "worldBosses: BOSSES.{}",
        "worldBosses: ALIVE[].DAMAGE.{}", "worldBosses: OWED.{}", "worldBosses: WEEK.*.{}",
    ];

    /// <summary>Every state is in the list, with its places or as one without.</summary>
    [Test]
    public void EveryStateIsDecided()
    {
        var keys = HnmoStateOwnershipTests.StatesInTheCode().Select(k => k.Key).ToHashSet(StringComparer.Ordinal);
        var decided = LoginNameStates.All.Select(s => s.Key).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(keys.Where(k => !decided.Contains(k) && !LoginNameStates.WithoutLoginNames.Contains(k)), Is.Empty, "Add new state to LoginNameStates: where does it have login names?");
            Assert.That(decided, Is.Unique);
            Assert.That(decided.Where(LoginNameStates.WithoutLoginNames.Contains), Is.Empty);
            Assert.That(decided.Except(DataClasses.Keys).Except(WithoutDataClass), Is.Empty, "This test needs the data class.");
        });
    }

    /// <summary>Every place leads to a text or to the keys of a dictionary of its data class: a renamed property is noticed.</summary>
    [Test]
    public void EveryPlaceExists()
    {
        var missing = LoginNameStates.All
            .Where(s => DataClasses.ContainsKey(s.Key))
            .SelectMany(s => s.Places.Where(p => !PlacesOf(s.Key).Contains(p.Path.ToUpperInvariant())).Select(p => $"{s.Key}: {p.Path}"));
        Assert.That(missing, Is.Empty);
    }

    /// <summary>Everything in the data classes that looks like a login name is in the list.</summary>
    [Test]
    public void EveryLoginNameIsListed()
    {
        var unlisted = LoginNameStates.All
            .Where(s => DataClasses.ContainsKey(s.Key))
            .SelectMany(s => PlacesOf(s.Key)
                .Where(p => LooksLikeALoginName().IsMatch(p) && !s.Places.Any(l => l.Path.Equals(p, StringComparison.OrdinalIgnoreCase)))
                .Select(p => $"{s.Key}: {p}"))
            .Except(OtherKeys)
            .Where(p => !(p.Contains("REFERENCE", StringComparison.Ordinal) && ReferencesWithoutLoginNames.Contains(p[..p.IndexOf(':', StringComparison.Ordinal)])));
        Assert.That(string.Join("\n", unlisted), Is.Empty, "Add it to LoginNameStates, or here when it is no login name.");
    }

    private static HashSet<string> PlacesOf(string key)
    {
        var name = DataClasses[key];
        var types = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name is { } n && n.StartsWith("HNMO.", StringComparison.Ordinal))
            .SelectMany(HnmoStateOwnershipTests.LoadableTypes)
            .Where(t => t.FullName?.EndsWith("." + name.Replace("[]", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal) is true)
            .ToList();
        Assert.That(types, Has.Count.EqualTo(1), $"{key}: {name}");
        var places = new HashSet<string>(StringComparer.Ordinal);
        Collect(name.EndsWith("[]", StringComparison.Ordinal) ? types[0].MakeArrayType() : types[0], string.Empty, places, []);
        return places;
    }

    private static void Collect(Type type, string path, HashSet<string> places, Type[] parents)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string))
        {
            places.Add(path);
        }
        else if (Interface(type, typeof(IReadOnlyDictionary<,>)) is { } dictionary)
        {
            if (dictionary[0] == typeof(string))
            {
                places.Add(path + ".{}");
            }

            Collect(dictionary[1], path + ".*", places, parents);
        }
        else if (Interface(type, typeof(IEnumerable<>)) is { } list)
        {
            Collect(list[0], path + "[]", places, parents);
        }
        else if (type.Namespace?.StartsWith("HNMO.", StringComparison.Ordinal) is true && !type.IsEnum && !parents.Contains(type))
        {
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(p => p.GetIndexParameters().Length == 0))
            {
                Collect(property.PropertyType, path.Length == 0 ? property.Name.ToUpperInvariant() : $"{path}.{property.Name.ToUpperInvariant()}", places, [.. parents, type]);
            }
        }
    }

    private static Type[]? Interface(Type type, Type wanted)
        => type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == wanted)?.GetGenericArguments();

    [GeneratedRegex(@"(LOGIN|LOGINNAME|(?<!BANK)ACCOUNTNAME|\bACCOUNT|BUYER|SELLER|INVITEDBY|REFERENCE|REFERENCES\[\]|LOGINS\[\]|ACCOUNTS\[\]|\{\})$")]
    private static partial Regex LooksLikeALoginName();
}
