// <copyright file="ExtraPrizeFieldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using System.Globalization;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Components.EasyForm;

/// <summary>
/// bUnit tests for <see cref="ExtraPrizeField"/> in both English and Vietnamese.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ExtraPrizeFieldTests
{
    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private GameConfiguration _game = null!;

    /// <summary>Sets up bUnit context with an item catalog covering active, level-capped, and inactive items.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        this._game = setup.CreateNew<GameConfiguration>();

        var bless = setup.CreateNew<ItemDefinition>();
        bless.Group = 14;
        bless.Number = 13;
        bless.Name = "Jewel of Bless||vi=Ngọc Ước Nguyện";
        bless.MaximumItemLevel = 0;
        bless.IsActive = true;
        this._game.Items.Add(bless);

        var sword = setup.CreateNew<ItemDefinition>();
        sword.Group = 0;
        sword.Number = 1;
        sword.Name = "Short Sword||vi=Kiếm Ngắn";
        sword.MaximumItemLevel = 11;
        sword.IsActive = true;
        this._game.Items.Add(sword);

        var inactive = setup.CreateNew<ItemDefinition>();
        inactive.Group = 14;
        inactive.Number = 102;
        inactive.Name = "Gaion's Order||vi=Lệnh Bài Gaion";
        inactive.MaximumItemLevel = 0;
        inactive.IsActive = false;
        this._game.Items.Add(inactive);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._game);

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton(source.Object);
    }

    /// <summary>Disposes bUnit and restores culture.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>Verifies default off state, EN &amp; VI labels, recipient mode visibility, item picker, level clamping, and removal.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void RendersAndEditsExtraPrizeInEnglishAndVietnamese(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var isVi = language == "vi";
        var prize = new ExtraEventPrize();
        var changeCalls = 0;

        var cut = this._context.Render<ExtraPrizeField>(parameters => parameters
            .Add(p => p.Id, "ep-test")
            .Add(p => p.Prize, prize)
            .Add(p => p.HasWinnerChoice, true)
            .Add(p => p.Game, this._game)
            .Add(p => p.Changed, () => changeCalls++));

        Assert.Multiple(() =>
        {
            Assert.That(prize.Enabled, Is.False);
            Assert.That(cut.Find("label[for='ep-test-enabled']").TextContent, Is.EqualTo(isVi ? "Quà tặng thêm" : "Extra prize"));
            Assert.That(cut.Find("#ep-test-summary").TextContent, Is.EqualTo(isVi ? "Đang tắt — không thay đổi gì so với phần thưởng sẵn có." : "Off — nothing changes from the event's normal prizes."));
            Assert.That(cut.FindAll("#ep-test-zen"), Is.Empty, "Zen input must stay collapsed while Extra prize is off.");
        });

        cut.Find("#ep-test-enabled").Change(true);
        Assert.That(prize.Enabled, Is.True);
        Assert.That(cut.FindAll("#ep-test-recipients"), Has.Count.EqualTo(1));

        cut.Find("#ep-test-zen").Change("50000");
        Assert.That(prize.Zen, Is.EqualTo(50_000));

        // Open the item lookup dialog and verify Classic/inactive items are excluded from the catalog.
        cut.Find("#ep-test-add button").Click();
        Assert.That(cut.Markup, Does.Not.Contain("Gaion's Order"));
        Assert.That(cut.Markup, Does.Not.Contain("Lệnh Bài Gaion"));

        cut.FindAll(".lookup-number__choice").First().Click(); // Swords/weapons group (0)
        var swordChoice = cut.FindAll(".lookup-number__choice").First(c => c.TextContent.Contains(isVi ? "Kiếm Ngắn" : "Short Sword", StringComparison.Ordinal));
        swordChoice.Click();

        Assert.That(prize.Items, Has.Count.EqualTo(1));

        cut.Find("#ep-test-count-0").Change("3");
        cut.Find("#ep-test-level-0").Change("15");
        cut.Find("#ep-test-chance-0").Change("25");

        Assert.Multiple(() =>
        {
            Assert.That(prize.Items[0].Count, Is.EqualTo(3));
            Assert.That(prize.Items[0].Level, Is.EqualTo(11), "Level must clamp to ItemDefinition.MaximumItemLevel.");
            Assert.That(prize.Items[0].ChancePercent, Is.EqualTo(25d));
            Assert.That(cut.Find("#ep-test-summary").TextContent, Does.Contain(isVi ? "Người thắng nhận:" : "Winners get:"));
            Assert.That(cut.Find("#ep-test-summary").TextContent, Does.Contain("25%"));
            Assert.That(changeCalls, Is.GreaterThanOrEqualTo(5));
        });

        cut.Find("#ep-test-remove-0").Click();
        Assert.That(prize.Items, Is.Empty);
    }

    /// <summary>Verifies events with no winner show no dropdown choice and display fixed finisher text in EN and VI.</summary>
    [TestCase("en", "Who gets it: everybody who finished.")]
    [TestCase("vi", "Người nhận: mọi người hoàn thành sự kiện.")]
    public void WithoutWinnerChoice_ShowsNoDropdownAndFixedFinisherNotice(string language, string expectedNotice)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var prize = new ExtraEventPrize { Enabled = true };

        var cut = this._context.Render<ExtraPrizeField>(parameters => parameters
            .Add(p => p.Id, "ep-nowinner")
            .Add(p => p.Prize, prize)
            .Add(p => p.HasWinnerChoice, false)
            .Add(p => p.Game, this._game));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#ep-nowinner-recipients"), Is.Empty);
            Assert.That(cut.Find("#ep-nowinner-recipients-fixed").TextContent, Is.EqualTo(expectedNotice));
        });
    }

    /// <summary>Verifies a previously saved inactive item shows a clear warning in the editor.</summary>
    [TestCase("en", "Not active in this season")]
    [TestCase("vi", "Không có hiệu lực trong season này")]
    public void InactiveSavedItemDisplaysWarning(string language, string expectedWarning)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Items = [new ExtraEventPrizeItem { Group = 14, Number = 102, Count = 1, Level = 0, ChancePercent = 100 }],
        };

        var cut = this._context.Render<ExtraPrizeField>(parameters => parameters
            .Add(p => p.Id, "ep-inactive")
            .Add(p => p.Prize, prize)
            .Add(p => p.Game, this._game));

        Assert.That(cut.Find(".extra-prize__warning").TextContent, Does.Contain(expectedWarning));
    }

    /// <summary>Verifies boss-killer and fixed-winner recipient wordings in English and Vietnamese.</summary>
    [TestCase("en", ExtraPrizeFixedRecipient.BossKiller, "Who gets it: the one who kills the boss.", "The one who kills the boss gets:")]
    [TestCase("vi", ExtraPrizeFixedRecipient.BossKiller, "Người nhận: người hạ gục boss.", "Người hạ gục boss nhận:")]
    [TestCase("en", ExtraPrizeFixedRecipient.Winner, "Who gets it: winners.", "Winners get:")]
    [TestCase("vi", ExtraPrizeFixedRecipient.Winner, "Người nhận: người thắng.", "Người thắng nhận:")]
    public void FixedRecipientWordings_ShowLocalizedNoticeAndSummaryWithoutDropdown(
        string language,
        ExtraPrizeFixedRecipient mode,
        string expectedNotice,
        string expectedSummaryPrefix)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var prize = new ExtraEventPrize { Enabled = true, Zen = 25_000 };

        var cut = this._context.Render<ExtraPrizeField>(parameters => parameters
            .Add(p => p.Id, "ep-fixed")
            .Add(p => p.Prize, prize)
            .Add(p => p.HasWinnerChoice, false)
            .Add(p => p.FixedRecipient, mode)
            .Add(p => p.Game, this._game));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#ep-fixed-recipients"), Is.Empty);
            Assert.That(cut.Find("#ep-fixed-recipients-fixed").TextContent, Is.EqualTo(expectedNotice));
            Assert.That(cut.Find("#ep-fixed-summary").TextContent, Does.StartWith(expectedSummaryPrefix));
        });
    }
}
