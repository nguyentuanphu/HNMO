// <copyright file="VipManagerValidationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Verifies #vip-scope-clarity scope text, positive offer validation, non-silent offer editing, and partial SaveAsync handling.</summary>
[TestFixture]
[NonParallelizable]
public class VipManagerValidationTests
{
    private BunitContext _context = null!;
    private CultureInfo _previousCulture = null!;
    private CultureInfo? _previousResource;
    private PlugInConfiguration _plugin = null!;
    private FaultInjectingAuditRepository _audit = null!;

    /// <summary>Initializes an isolated VIP manager page test harness.</summary>
    /// <returns>The async setup task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousResource = Resources.Culture;
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var game = setup.CreateNew<GameConfiguration>();
        foreach (var definition in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
        {
            game.Attributes.Add(setup.CreateNew<AttributeDefinition>(definition.Id, definition.Designation, definition.Description));
        }

        this._plugin = setup.CreateNew<PlugInConfiguration>();
        this._plugin.TypeId = typeof(VipPlugIn).GUID;
        this._plugin.IsActive = true;
        this._plugin.SetConfiguration(new VipConfiguration(), null);
        game.PlugInConfigurations.Add(this._plugin);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(value => value.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        var login = new Mock<ILoginServer>();
        this._audit = new FaultInjectingAuditRepository();
        var contextMock = new Mock<IAdminOperationContext>();
        contextMock.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(new AdminActor("test-admin-id", "test-admin", "panel", [AdminRoles.Administrator])));
        var executor = new AdminOperationExecutor(
            contextMock.Object,
            this._audit,
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings { IsDemo = false });
        var confirmations = new AdminChangeConfirmation(TimeProvider.System);
        var settings = new AdminWriteSettings { ReadOnly = false };
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPlayerStateChangedPlugIn, VipPlugIn>();
        var plugins = new PluginWriteOperations(provider, source.Object, manager, executor, confirmations, settings);
        var operations = new VipAdminOperations(
            provider,
            source.Object,
            login.Object,
            executor,
            confirmations,
            settings,
            NullLogger<VipAdminOperations>.Instance,
            TimeProvider.System,
            VipStateStore.CreateInMemory(),
            _ => { });
        this._context = new();
        this._context.Services.AddLogging();
        this._context.Services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(plugins);
        this._context.Services.AddSingleton(operations);
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Restores culture and disposes the bUnit context.</summary>
    /// <returns>The async teardown task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this._context.DisposeAsync().ConfigureAwait(false);
        CultureInfo.CurrentUICulture = this._previousCulture;
        Resources.Culture = this._previousResource;
    }

    /// <summary>Bilingual scope clarity notes guide admins on /account.html#vip and Classic 0.97d rules.</summary>
    /// <param name="language">The admin panel UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void ScopeClarityStatesAccountVipLinkAndClassicNotes(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Resources.Culture = CultureInfo.CurrentUICulture;
        var page = this._context.Render<VipManager>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#vip-scope-clarity"), Has.Count.EqualTo(1)));

        var text = page.Find("#vip-scope-clarity").TextContent;
        Assert.That(text, Does.Contain("/account.html#vip"));
        Assert.That(text, Does.Contain("Alt+U"));
        Assert.That(text, Does.Contain("Classic 0.97d"));
        Assert.That(text, Does.Contain("Cash Shop"));
        if (language == "vi")
        {
            Assert.That(text, Does.Contain("Desktop"));
            Assert.That(text, Does.Contain("hằng ngày").IgnoreCase);
        }
        else
        {
            Assert.That(text, Does.Contain("Desktop"));
            Assert.That(text, Does.Contain("daily free coins").IgnoreCase);
        }
    }

    /// <summary>Newly added levels and offers default to a positive price, while zero price or zero offers cannot be saved.</summary>
    [Test]
    public void AddDefaultsPositivePriceAndRejectsZeroPriceOrEmptyOffers()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        Resources.Culture = CultureInfo.CurrentUICulture;
        var page = this._context.Render<VipManager>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#vip-save"), Has.Count.EqualTo(1)));

        var addLevelButton = page.FindAll("button").Single(b => b.TextContent.Trim() == Resources.VipManagerAddLevel);
        addLevelButton.Click();
        var priceInputs = page.FindAll("input").Where(i => i.GetAttribute("title") == Resources.VipManagerPriceHint).ToList();
        Assert.That(priceInputs.Last().GetAttribute("value"), Is.EqualTo("100"));

        // Adding another offer on a level also defaults to 100 coins.
        var lastLevelCard = page.FindAll(".card.card-body").Last();
        lastLevelCard.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == Resources.VipManagerAddOffer).Click();
        var lastCardPrices = page.FindAll(".card.card-body").Last()
            .QuerySelectorAll("input")
            .Where(i => i.GetAttribute("title") == Resources.VipManagerPriceHint)
            .ToList();
        Assert.That(lastCardPrices, Has.Count.EqualTo(2));
        Assert.That(lastCardPrices.Last().GetAttribute("value"), Is.EqualTo("100"));

        // Zero price must be rejected cleanly without persisting.
        priceInputs = page.FindAll("input").Where(i => i.GetAttribute("title") == Resources.VipManagerPriceHint).ToList();
        priceInputs[0].Change("0");
        page.Find("#vip-save").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#vip-status-message").TextContent, Does.Not.Contain(Resources.VipManagerSaved)));
        Assert.That(this._plugin.GetConfiguration<VipConfiguration>(null)!.Levels[0].Offers[0].Price, Is.EqualTo(100));

        // Restore valid price, then verify removing all offers from a level prevents saving.
        page.FindAll("input").First(i => i.GetAttribute("title") == Resources.VipManagerPriceHint).Change("150");
        lastLevelCard = page.FindAll(".card.card-body").Last();
        var removeButtons = lastLevelCard.QuerySelectorAll("button").Where(b => b.TextContent.Trim() == Resources.VipManagerRemoveOffer).ToList();
        for (var i = 0; i < removeButtons.Count; i++)
        {
            page.FindAll(".card.card-body").Last()
                .QuerySelectorAll("button")
                .First(b => b.TextContent.Trim() == Resources.VipManagerRemoveOffer)
                .Click();
        }
        page.Find("#vip-save").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#vip-status-message").TextContent, Does.Not.Contain(Resources.VipManagerSaved)));
        Assert.That(this._plugin.GetConfiguration<VipConfiguration>(null)!.Levels, Has.Count.EqualTo(3));
    }

    /// <summary>Clearing or entering non-numeric values in OfferDays or OfferPrice does not silently persist old values.</summary>
    [Test]
    public void ClearingOrInvalidOfferInputRefusesSaveInsteadOfKeepingStaleValue()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        Resources.Culture = CultureInfo.CurrentUICulture;
        var page = this._context.Render<VipManager>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#vip-save"), Has.Count.EqualTo(1)));

        page.FindAll("input").First(i => i.GetAttribute("title") == Resources.VipManagerPriceHint).Change(string.Empty);
        Assert.That(page.FindAll("input").First(i => i.GetAttribute("title") == Resources.VipManagerPriceHint).GetAttribute("value"), Is.EqualTo(string.Empty));
        page.Find("#vip-save").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#vip-status-message").TextContent, Does.Not.Contain(Resources.VipManagerSaved)));
        Assert.That(this._plugin.GetConfiguration<VipConfiguration>(null)!.Levels[0].Offers[0].Price, Is.EqualTo(100));

        page.FindAll("input").First(i => i.GetAttribute("title") == Resources.VipManagerDaysHint).Change("abc");
        Assert.That(page.FindAll("input").First(i => i.GetAttribute("title") == Resources.VipManagerDaysHint).GetAttribute("value"), Is.EqualTo("abc"));
        page.Find("#vip-save").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#vip-status-message").TextContent, Does.Not.Contain(Resources.VipManagerSaved)));
        Assert.That(this._plugin.GetConfiguration<VipConfiguration>(null)!.Levels[0].Offers[0].Days, Is.EqualTo(7));

        // Fixing both fields allows saving cleanly.
        page.FindAll("input").First(i => i.GetAttribute("title") == Resources.VipManagerDaysHint).Change("14");
        page.FindAll("input").First(i => i.GetAttribute("title") == Resources.VipManagerPriceHint).Change("250");
        page.Find("#vip-save").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#vip-status-message").TextContent, Does.Contain(Resources.VipManagerSaved)));
        var saved = this._plugin.GetConfiguration<VipConfiguration>(null)!;
        Assert.That(saved.Levels[0].Offers[0].Days, Is.EqualTo(14));
        Assert.That(saved.Levels[0].Offers[0].Price, Is.EqualTo(250));
    }

    /// <summary>When ReplaceFromPanelAsync succeeds and SetActiveAsync fails, SaveAsync reports a bilingual partial-save warning and refreshes active state.</summary>
    /// <param name="language">The admin panel UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void PartialSaveFailureWhenSetActiveFailsShowsExplicitBilingualWarning(string language)
    {
        this._plugin.IsActive = false;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Resources.Culture = CultureInfo.CurrentUICulture;
        var page = this._context.Render<VipManager>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#vip-enabled"), Has.Count.EqualTo(1)));

        page.FindAll("input").First(i => i.GetAttribute("title") == Resources.VipManagerPriceHint).Change("175");
        page.Find("#vip-enabled").Change(true);
        this._audit.FailOperation = "plugins_set_active";

        page.Find("#vip-save").Click();
        page.WaitForAssertion(() =>
        {
            var status = page.Find("#vip-status-message").TextContent;
            Assert.That(status, Does.Not.EqualTo(Resources.VipManagerUnavailable));
            Assert.That(status, Does.Not.Contain(Resources.VipManagerSaved));
            if (language == "vi")
            {
                Assert.That(status, Does.Contain("kích hoạt"));
            }
            else
            {
                Assert.That(status, Does.Contain("activating"));
            }
        });

        Assert.That(this._plugin.GetConfiguration<VipConfiguration>(null)!.Levels[0].Offers[0].Price, Is.EqualTo(175));
        Assert.That(this._plugin.IsActive, Is.False);
        Assert.That(page.Find("#vip-enabled").HasAttribute("checked"), Is.False);
    }

    private sealed class FaultInjectingAuditRepository : IAdminAuditRepository
    {
        private readonly InMemoryAdminAuditRepository _inner = new();

        public string? FailOperation { get; set; }

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => this._inner.GetAsync(id, cancellationToken);

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
        {
            if (this.FailOperation is { } op && string.Equals(entry.Operation, op, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated plugin activation audit failure");
            }

            return this._inner.AddAsync(entry, cancellationToken);
        }

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default)
            => this._inner.CompleteAsync(id, outcome, resultJson, cancellationToken);

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default)
            => this._inner.ReadAsync(offset, limit, cancellationToken);
    }
}
