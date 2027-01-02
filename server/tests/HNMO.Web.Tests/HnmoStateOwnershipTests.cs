// <copyright file="HnmoStateOwnershipTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Which program keeps which data next to a Shared Host (i301): what one program writes, another one has to read. A write
/// to the wrong place is refused with words instead of being saved where nobody looks.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HnmoStateOwnershipTests
{
    /// <summary>The state of each season. New state belongs here or in <see cref="HnmoStateOwnership"/>.</summary>
    private static readonly string[] SeasonState =
    [
        "absentGuildMasters", "accountSafety", "activityLog.entry", "antiCheatAudit", "antiCheatPlayFlags", "arena", "autoplay.dailyUsage", "autoplay.humanLoopPrefs", "autoplay.savedLootFilters", "bot_store_daily_purchases", "bot_store_sold_items", "bugReports", "catchupCap", "combiningLeftovers", "community",
        "customRanks", "duplicateItems", "economy.dailySnapshot", "engagement.dailyPkPairs", "engagement.dailyProgress", "engagement.passClaim", "engagement.passPoints", "engagement.weeklyPayout", "engagement.weeklyScore", "engagement.weeklySnapshot", "escrow", "eventAlerts", "event_daily_entries", "giftBox.activity", "giftBox.coinsHeld", "giftBox.letter",
        "giftBox.send", "giftCodes", "gm.permissions", "gmManager", "guilds", "holidayRuntime", "hostWindow", "itemMarket", "itemStacks.account",
        "jewelBank", "liveViewAlerts", "liveViewConfig", "liveViewHistory", "luckyNumber", "marriage", "missions", "moneyGates", "monster.kills", "mountChain", "multiVault.account", "multiVault.storage",
        "news", "offlineWhispers", "onboarding", "partyOptions", "playerInspect.hideEquipment.account", "playerInspect.hideEquipment.char", "playerRanking", "playerStore.pendingLock", "playerStore.pendingSale", "qol", "resets",
        "s6Events", "s9.muun", "s9Events", "seasonPlan", "serverRates", "stateRetention", "storage.overflow.corrupt",
        "storage.overflow.items", "storage.overflow.notices", "talismans", "timetable", "topRaces", "topUpMilestones", "unpaidCoinGrants",
        "websiteStripeTestCheckout", "websiteTestTopUp", "websiteTestTopUpOrders", "websiteHallOfFame.month", "websiteTracker.optOut", "worldBosses",
    ];

    private string? _previousHostMode;
    private DirectoryInfo _dir = null!;

    /// <summary>A folder for the state files.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        this._dir = Directory.CreateTempSubdirectory("hnmo-ownership-");
    }

    /// <summary>Puts the environment back.</summary>
    [TearDown]
    public void TearDown()
    {
        SetProgram(this._previousHostMode);
        this._dir.Delete(recursive: true);
    }

    /// <summary>Finds the names of the sections and features in the code.</summary>
    /// <returns>The names, and where they are.</returns>
    internal static List<(string Key, string Where)> StatesInTheCode()
        => AppDomain.CurrentDomain.GetAssemblies()
            .Concat([typeof(HNMO.Web.AdminPanel.Pages.NewsManager).Assembly, typeof(BankTopUpPendingStore).Assembly, typeof(HNMO.Persistence.StorageOverflowRecoveryStore).Assembly])
            .Distinct()
            .Where(a => a.GetName().Name is { } name && name.StartsWith("HNMO.", StringComparison.Ordinal) && !name.EndsWith("Tests", StringComparison.Ordinal))
            .SelectMany(LoadableTypes)
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string)
                && (f.Name.EndsWith("Section", StringComparison.Ordinal) || f.Name.EndsWith("SectionKey", StringComparison.Ordinal)
                    || f.Name.EndsWith("Feature", StringComparison.Ordinal) || f.Name.EndsWith("FeatureKey", StringComparison.Ordinal)))
            .Where(f => f.DeclaringType!.Namespace?.StartsWith("HNMO.GameLogic", StringComparison.Ordinal) is true
                || f.DeclaringType.Namespace?.StartsWith("HNMO.Persistence", StringComparison.Ordinal) is true
                || f.DeclaringType.Namespace?.StartsWith("HNMO.Web.AdminPanel", StringComparison.Ordinal) is true
                || f.DeclaringType == typeof(HnmoStateOwnership))
            .Select(f => (Key: (string)f.GetRawConstantValue()!, Where: $"{f.DeclaringType!.Name}.{f.Name}"))
            .ToList();

    /// <summary>Every section and feature in the code is either the Shared Host's or a season's, decided by somebody.</summary>
    [Test]
    public void EveryStateHasAnOwner()
    {
        var keys = StatesInTheCode();
        var undecided = keys.Where(k => !SeasonState.Contains(k.Key) && !HnmoStateOwnership.IsSharedSection(k.Key) && !HnmoStateOwnership.IsSharedFeature(k.Key))
            .Select(k => $"{k.Key} ({k.Where})");
        Assert.Multiple(() =>
        {
            Assert.That(keys, Has.Count.GreaterThan(60));
            Assert.That(undecided, Is.Empty, "Add new state to HnmoStateOwnership when the Shared Host keeps it, otherwise to this test.");
            Assert.That(SeasonState.Where(k => HnmoStateOwnership.IsSharedSection(k) || HnmoStateOwnership.IsSharedFeature(k)), Is.Empty);
            Assert.That(HnmoStateOwnership.ActivityLogFeature, Is.EqualTo(ActivityLogStore.FeatureKey));
        });
    }

    /// <summary>The Shared Host never writes a season's section, and a season next to it never the top-ups; alone it writes all.</summary>
    /// <param name="mode">The program.</param>
    /// <param name="news">Whether it may write the news.</param>
    /// <param name="topUps">Whether it may write the top-ups.</param>
    [TestCase(null, true, true)]
    [TestCase("shared", false, true)]
    [TestCase("realm", true, false)]
    public void OnlyTheOwnerWrites(string? mode, bool news, bool topUps)
    {
        var store = HnmoStateStore.Open(Path.Combine(this._dir.FullName, "other.json"))!;
        SetProgram(mode);
        Assert.Multiple(() =>
        {
            Check("news", news, "each season", "từng mùa");
            Check("giftCodes", news, "each season", "từng mùa");
            Check("unpaidCoinGrants", news, "each season", "từng mùa");
            Check("accountSafety", news, "each season", "từng mùa");
            Check("bankTopUps", topUps, "Shared Host", "dùng chung");
            Check("hostFeaturePauses", true, string.Empty, string.Empty);
            Assert.That(() => HnmoStateOwnership.EnsureFeatureWritableHere("giftBox.send"), news ? Throws.Nothing : Throws.TypeOf<HnmoStateOwnershipException>());
            Assert.That(() => HnmoStateOwnership.EnsureFeatureWritableHere("moderation.ban"), Throws.Nothing);
            Assert.That(() => HnmoStateOwnership.EnsureFeatureWritableHere(ActivityLogStore.FeatureKey), Throws.Nothing);
        });

        void Check(string section, bool allowed, string en, string vi)
        {
            Assert.That(
                () => store.WriteSection(section, new[] { 1 }, JsonSerializerOptions.Default),
                allowed ? Throws.Nothing : Throws.TypeOf<HnmoStateOwnershipException>().With.Message.Contains(en).And.Message.Contains(vi),
                section);
            Assert.That(store.HasSection(section), Is.EqualTo(allowed), section);
        }
    }

    /// <summary>An operation of the panel, the API or an AI helper says why nothing was saved, instead of an unknown error.</summary>
    [Test]
    public void OperationSaysWhereTheDataIs()
    {
        SetProgram("shared");
        var store = HnmoStateStore.Open(Path.Combine(this._dir.FullName, "other.json"))!;
        Assert.That(
            async () => await AdminOperationTestServices.CreateExecutor().ExecuteAsync(
                HNMO.Persistence.AdminAuth.AdminRoles.Administrator,
                "news_save",
                new { },
                _ =>
                {
                    store.WriteSection("news", new[] { 1 }, JsonSerializerOptions.Default);
                    return ValueTask.FromResult(true);
                },
                CancellationToken.None).ConfigureAwait(false),
            Throws.TypeOf<AdminOperationException>().With.Message.Contains("each season").And.Message.Contains("từng mùa"));
    }

    internal static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    private static void SetProgram(string? hostMode)
        => Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, hostMode);
}
