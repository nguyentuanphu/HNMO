// <copyright file="TopUpMilestonesPageTests.cs" company="HNMO">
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
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// bUnit tests for <see cref="TopUpMilestones"/> admin page.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class TopUpMilestonesPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private string _file = null!;
    private PlugInConfiguration _plugin = null!;

    /// <summary>Sets up the bUnit test context and in-memory persistence.</summary>
    /// <returns>A task representing initialization.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-topup-milestones-page-{Guid.NewGuid():N}.json");

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        var plugin = this._plugin = setup.CreateNew<PlugInConfiguration>();
        plugin.TypeId = typeof(TopUpMilestonesPlugIn).GUID;
        plugin.IsActive = true;
        plugin.CustomConfiguration = JsonSerializer.Serialize(new TopUpMilestonesConfiguration { FileName = this._file });
        config.PlugInConfigurations.Add(plugin);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPlayerStateChangedPlugIn, TopUpMilestonesPlugIn>();
        var writes = new PluginWriteOperations(
            provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(writes);
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<TopUpMilestones>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Cleans up temporary resources.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        File.Delete(this._file);
        File.Delete(this._file + ".bak");
    }

    /// <summary>Verifies rendering, help toggle, step list, and manual VND confirmation.</summary>
    [Test]
    public void RendersSettingsHelpAndRecordsManualTopUp()
    {
        var cut = this._context.Render<TopUpMilestones>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#topup-milestones-steps .topup-step"), Has.Count.EqualTo(5)), LoadTimeout);

        Assert.That(cut.FindAll("details.page-help"), Has.Count.EqualTo(1));

        cut.Find("#manual-login").Change("alice");
        cut.Find("#manual-vnd").Change("250000");
        cut.Find("#manual-ref").Change("TX-MANUAL-1");
        cut.Find("#manual-record-btn").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("#topup-milestones-accounts").TextContent, Does.Contain("alice")), LoadTimeout);
        Assert.That(cut.Find("#topup-milestones-accounts").TextContent, Does.Contain("250,000"));
    }

    /// <summary>Verifies that changing one amount keeps every other value, also an item this season doesn't have and a large quantity.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        var before = new TopUpMilestonesConfiguration { FileName = this._file, TimeZone = "Mars/Base" };
        before.Steps[0].Items.Add(new() { Group = 15, Number = 498, Level = 3, Quantity = 7 });
        before.Steps[1].Items[0].Quantity = 120;
        (before.Steps[2].Coins, before.Steps[2].CoinType, before.Steps[2].Zen) = (200_000_000, CashShopCoinType.GoblinPoints, 7);
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(before);
        var cut = this._context.Render<TopUpMilestones>();
        cut.WaitForState(() => cut.FindAll(".topup-step").Count == 5, LoadTimeout);
        Assert.That(cut.Find(".topup-step").TextContent, Does.Contain("100,000 VND in total: 200 WCoinC").And.Contain("7 × something unknown in this season +3"));
        for (var i = 0; i < 5; i++)
        {
            cut.FindAll(".topup-step")[i].TriggerEvent("ontoggle", EventArgs.Empty);
        }

        cut.Find(".topup-step[data-step='step-5m'] .step-threshold input").Change("6000000");
        Assert.That(cut.Find("#topup-milestones-settings").TextContent, Does.Contain("5 gifts, from 100,000 to 6 million VND"));
        cut.Find("#topup-milestones-save").Click();
        cut.WaitForState(() => this._plugin.CustomConfiguration?.Contains("6000000", StringComparison.Ordinal) is true, LoadTimeout);

        before.Steps[4].ThresholdVnd = 6_000_000;
        var saved = JsonSerializer.Deserialize<TopUpMilestonesConfiguration>(this._plugin.CustomConfiguration!)!;
        Assert.That(JsonSerializer.Serialize(saved), Is.EqualTo(JsonSerializer.Serialize(before)));
    }

    /// <summary>Verifies the page, help and validation use EN+VI only and fall back other cultures to English.</summary>
    [TestCase("en", "Top-up milestones", "Configure cumulative VND", "Invalid item syntax", "Enter login name")]
    [TestCase("vi", "Thưởng mốc nạp", "mốc", "Cú pháp vật phẩm không hợp lệ", "Nhập tên tài khoản")]
    [TestCase("de", "Top-up milestones", "Turn Active on", "Invalid item syntax", "Enter login name")]
    [TestCase("zh-CN", "Top-up milestones", "Turn Active on", "Invalid item syntax", "Enter login name")]
    public void LocalizesMilestoneControlsAndValidation(string culture, string title, string help, string invalidItem, string invalidTransfer)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var cut = this._context.Render<TopUpMilestones>();
        cut.WaitForElement("#topup-milestones-settings", LoadTimeout);

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo(title));
        Assert.That(cut.Find("details.page-help").TextContent, Does.Contain(help));
        cut.Find("#manual-record-btn").Click();
        Assert.That(cut.Find("#topup-milestones-errors").TextContent, Does.Contain(invalidTransfer));

        var errors = TopUpMilestones.ValidateAndBuildSteps(
            [new() { Id = "invalid", ThresholdVnd = 100_000, ItemsText = "bad-syntax" }],
            out _);
        Assert.That(errors.Single(), Does.Contain(invalidItem));
    }

    /// <summary>Verifies step validation catches duplicate IDs and invalid item syntax.</summary>
    [Test]
    public void ValidatesStepDrafts()
    {
        var drafts = new[]
        {
            new TopUpMilestones.StepDraft { Id = "s1", ThresholdVnd = 100_000, ItemsText = "14:13:0:1" },
            new TopUpMilestones.StepDraft { Id = "s1", ThresholdVnd = 200_000 },
            new TopUpMilestones.StepDraft { Id = "s2", ThresholdVnd = -5 },
            new TopUpMilestones.StepDraft { Id = "s3", ThresholdVnd = 300_000, ItemsText = "bad-syntax" },
        };

        var errors = TopUpMilestones.ValidateAndBuildSteps(drafts, out var built);
        Assert.That(errors, Has.Count.EqualTo(3));
        Assert.That(built, Has.Count.EqualTo(1));
    }
}
