// <copyright file="ActivityLogPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// bUnit tests for the admin panel's Player activity log page (<c>/activity-log</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ActivityLogPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private PlugInConfiguration _plugin = null!;
    private InMemoryPersistenceContextProvider _provider = null!;
    private GameConfiguration _configuration = null!;
    private string _file = null!;

    /// <summary>Sets up the admin page context and test activity store.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        ActivityLogStore.ResetForTests();
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-act-page-{Guid.NewGuid():N}.json");
        this._provider = new InMemoryPersistenceContextProvider();
        using (var setup = this._provider.CreateNewContext())
        {
            this._configuration = setup.CreateNew<GameConfiguration>();
            this._plugin = setup.CreateNew<PlugInConfiguration>();
            this._plugin.TypeId = typeof(ActivityLogPlugIn).GUID;
            this._plugin.IsActive = true;
            this._plugin.CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration
            {
                FileName = this._file,
                Enabled = true,
                OnlyValuableDropsAndPickups = true,
                MinValuableDropLevel = 7,
                RetentionDays = 30,
            });
            this._configuration.PlugInConfigurations.Add(this._plugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var store = ActivityLogStore.Open(this._file);
        store.Append(new ActivityLogEntry
        {
            TimestampUtc = new DateTime(2026, 11, 16, 1, 30, 0, DateTimeKind.Utc), // 12:30 AEDT
            Kind = ActivityKind.Trade,
            Account = "alice",
            Character = "AliceBM",
            PartnerAccount = "bob",
            PartnerCharacter = "BobDW",
            ItemSummary = "Excellent Bone Blade +9",
            ItemIds = "item-guid-111",
            ZenDelta = 500000,
            Details = "ZenGave=0;ZenGot=500000",
        });
        store.Append(new ActivityLogEntry
        {
            TimestampUtc = new DateTime(2026, 11, 16, 2, 0, 0, DateTimeKind.Utc), // 13:00 AEDT
            Kind = ActivityKind.ChaosMix,
            Account = "charlie",
            Character = "CharlieElf",
            PartnerCharacter = "Chaos Goblin",
            ItemSummary = "Wings of Dragon +0",
            Details = "Result=Success",
        });

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._configuration);
        var manager = new PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
        var writes = new PluginWriteOperations(
            this._provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(this._provider);
        this._context.Services.AddSingleton(writes);
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<ActivityLog>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Disposes bUnit and temporary files.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        ActivityLogStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>Verifies rendering, Sydney timestamps, help toggle, filtering, and saving settings.</summary>
    [Test]
    public void FiltersEntriesTogglesHelpAndSavesSettings()
    {
        var cut = this._context.Render<ActivityLog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(2)), LoadTimeout);

        Assert.That(cut.Markup, Contains.Substring("2026-11-16 12:30:00"));
        Assert.That(cut.Markup, Contains.Substring("Excellent Bone Blade +9"));

        Assert.That(cut.Find("details.page-help").TextContent, Contains.Substring("Sydney date/time"));

        cut.Find("#al-item").Change("item-guid-111");
        cut.Find("#al-search").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(1)), LoadTimeout);
        Assert.That(cut.Find("#al-table").TextContent, Contains.Substring("alice"));

        cut.Find("#al-clear").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(2)), LoadTimeout);

        cut.Find("#al-min-level").Change("9");
        cut.Find("#al-save").Click();
        cut.WaitForAssertion(() => Assert.That(this.Saved()?.MinValuableDropLevel, Is.EqualTo(9)), LoadTimeout);
    }

    /// <summary>Verifies Vietnamese localization renders cleanly.</summary>
    [Test]
    public void RendersVietnameseLabelsWhenCultureIsVietnamese()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var cut = this._context.Render<ActivityLog>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Nhật ký hoạt động")), LoadTimeout);
        Assert.That(cut.Find("#al-search").TextContent, Is.EqualTo("Tìm kiếm"));
    }

    /// <summary>
    /// The PvP mode filter shows only the kills of that mode, each with its mode badge; Clear shows all again.
    /// REBUILD of 3d30a01f.
    /// </summary>
    [Test]
    public void PvpModeFilterShowsOnlyThatModeWithItsBadge()
    {
        var store = ActivityLogStore.Open(this._file);
        var at = new DateTime(2026, 11, 16, 3, 0, 0, DateTimeKind.Utc);
        store.Append(new ActivityLogEntry { TimestampUtc = at, Kind = ActivityKind.PvpKill, Account = "dave", Character = "DaveBK", PartnerAccount = "erin", PartnerCharacter = "ErinSM", PvpMode = ActivityPvpMode.Field });
        store.Append(new ActivityLogEntry { TimestampUtc = at.AddMinutes(1), Kind = ActivityKind.PvpKill, Account = "frank", Character = "FrankMG", PartnerAccount = "gina", PartnerCharacter = "GinaElf", PvpMode = ActivityPvpMode.Duel });

        var cut = this._context.Render<ActivityLog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(4)), LoadTimeout);
        Assert.That(cut.FindAll("#al-pvp option").Select(o => o.GetAttribute("value")), Is.EqualTo(new[] { string.Empty }.Concat(Enum.GetNames<ActivityPvpMode>())));

        cut.Find("#al-pvp").Change(nameof(ActivityPvpMode.Duel));
        cut.Find("#al-search").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(1)), LoadTimeout);
        Assert.That(cut.Find("#al-table").TextContent, Contains.Substring("frank"));
        Assert.That(cut.Find(".al-pvp-mode").TextContent, Is.EqualTo("Duel"));

        cut.Find("#al-clear").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(4)), LoadTimeout);
        Assert.That(cut.FindAll(".al-pvp-mode").Select(b => b.TextContent), Is.EquivalentTo(new[] { "Field PK", "Duel" }));
    }

    /// <summary>
    /// Two accounts show exactly the entries between them, in both directions, and combine with the type filter.
    /// REBUILD of 209b252d.
    /// </summary>
    [Test]
    public void TwoAccountFilterShowsOnlyEntriesBetweenThemBothWays()
    {
        var store = ActivityLogStore.Open(this._file);
        var at = new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc);
        store.Append(new ActivityLogEntry { TimestampUtc = at, Kind = ActivityKind.Trade, Account = "bob", Character = "BobDW", PartnerAccount = "alice", PartnerCharacter = "AliceBM", ItemSummary = "Jewel of Soul" });
        store.Append(new ActivityLogEntry { TimestampUtc = at.AddMinutes(1), Kind = ActivityKind.PvpKill, Account = "alice", PartnerAccount = "bob", PvpMode = ActivityPvpMode.Field });
        store.Append(new ActivityLogEntry { TimestampUtc = at.AddMinutes(2), Kind = ActivityKind.Trade, Account = "alice", PartnerAccount = "bobby", ItemSummary = "Jewel of Life" });

        var cut = this._context.Render<ActivityLog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(5)), LoadTimeout);

        cut.Find("#al-account").Change("Alice");
        cut.Find("#al-pair-account").Change("bob");
        cut.Find("#al-search").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(3)), LoadTimeout);
        Assert.That(cut.Find("#al-table").TextContent, Does.Not.Contain("Jewel of Life"), "bobby is another account");

        cut.Find("#al-kind").Change(nameof(ActivityKind.PvpKill));
        cut.Find("#al-search").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(1)), LoadTimeout);

        cut.Find("#al-clear").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-table tbody tr"), Has.Count.EqualTo(5)), LoadTimeout);
        Assert.That(cut.Find("#al-pair-account").GetAttribute("value"), Is.Empty);
    }

    /// <summary>Every PvP mode has its own English and Vietnamese label; unknown filter values select all modes. REBUILD of 3d30a01f.</summary>
    [Test]
    public void PvpModeLabelsAreLocalizedAndUnknownFilterValuesSelectAll()
    {
        foreach (var culture in new[] { "en", "vi" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            Assert.That(Enum.GetValues<ActivityPvpMode>().Select(ActivityLog.PvpModeLabel).ToList(), Is.Unique, culture);
        }

        Assert.That(ActivityLog.PvpModeLabel(ActivityPvpMode.Siege), Is.EqualTo("Công thành"));
        Assert.That(ActivityLog.BuildQuery(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, "99", null, null).PvpMode, Is.Null);
        Assert.That(ActivityLog.BuildQuery(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, "NotAMode", null, null).PvpMode, Is.Null);
        Assert.That(ActivityLog.BuildQuery(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, nameof(ActivityPvpMode.Arena), null, null).PvpMode, Is.EqualTo(ActivityPvpMode.Arena));
    }

    /// <summary>Changing the cleanup period after a preview clears both the preview and the typed confirmation word.</summary>
    [Test]
    public async Task ChangingCleanupPeriodClearsPreviewAndTypedConfirmationAsync()
    {
        var cut = this._context.Render<ActivityLog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#al-cleanup-days"), Has.Count.EqualTo(1)), LoadTimeout);

        var previewField = typeof(ActivityLog).GetField("_cleanupPreview", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await cut.InvokeAsync(() =>
        {
            previewField.SetValue(cut.Instance, new HNMO.Persistence.ArchivedActivityCleanupPreview("Season 6.3", 5, 1024));
        }).ConfigureAwait(false);
        cut.Render();

        Assert.That(cut.FindAll("#al-cleanup-summary"), Has.Count.EqualTo(1));
        cut.Find("#al-cleanup-confirm").Input("CLEANUP");
        Assert.That(cut.Find("#al-cleanup-run").HasAttribute("disabled"), Is.False);

        cut.Find("#al-cleanup-days").Change("365");

        Assert.That(cut.FindAll("#al-cleanup-summary"), Is.Empty);
        Assert.That(cut.FindAll("#al-cleanup-confirm"), Is.Empty);
        Assert.That(cut.FindAll("#al-cleanup-run"), Is.Empty);
    }

    private ActivityLogConfiguration? Saved() =>
        this._plugin.CustomConfiguration is { } json ? JsonSerializer.Deserialize<ActivityLogConfiguration>(json) : null;
}
