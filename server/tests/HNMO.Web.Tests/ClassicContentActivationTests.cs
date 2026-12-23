// <copyright file="ClassicContentActivationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// C3 Admin Panel &amp; Operations tests: verifies that Classic keeps content activation, Castle Siege,
/// and Cash Shop catalog visible in <see cref="AdminNavCatalog"/>; that Admin Panel operations refuse
/// creating or stocking inactive Classic items; and that "Classic content" lets the admin toggle single
/// entries back on.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicContentActivationTests
{
    private CultureInfo? _previousUiCulture;

    /// <summary>Sets English culture.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousUiCulture!;
    }

    /// <summary>
    /// Classic Admin menu keeps Content Activation ("Classic content"), Castle Siege, and Cash Shop catalog
    /// visible, while still hiding S6/S9/Arena-only pages.
    /// </summary>
    [Test]
    public void ClassicNavMenuShowsContentActivationCastleSiegeAndCashShopCatalog()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminNavCatalog.FindByRoute("content-activation")!.IsShownIn(HnmoSeasonInstance.Classic), Is.True);
            Assert.That(AdminNavCatalog.FindByRoute("castle-siege")!.IsShownIn(HnmoSeasonInstance.Classic), Is.True);
            Assert.That(AdminNavCatalog.FindByRoute("cash-shop-catalog")!.IsShownIn(HnmoSeasonInstance.Classic), Is.True);
            Assert.That(AdminNavCatalog.FindByRoute("s9-systems")!.IsShownIn(HnmoSeasonInstance.Classic), Is.False);
            Assert.That(AdminNavCatalog.FindByRoute("mounts")!.IsShownIn(HnmoSeasonInstance.Classic), Is.False);
        });
    }

    /// <summary>
    /// Admin Panel item-creation operations (<see cref="CharacterWriteOperations.AddItemAsync"/>,
    /// <see cref="GremoryCaseAdminOperations.GiveAsync"/>, <see cref="ShopEditorOperations.SaveAsync"/>,
    /// <see cref="CashShopCatalogCheck.GetIssues"/>, and <see cref="GiftCodes.Validate"/>) must refuse
    /// inactive items.
    /// </summary>
    [Test]
    public async Task AdminPanelOperationsRefuseInactiveClassicItemsAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        ItemDefinition inactiveSword;
        MonsterDefinition merchant;
        using (var setup = persistence.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            inactiveSword = setup.CreateNew<ItemDefinition>();
            inactiveSword.Group = 0;
            inactiveSword.Number = 58;
            inactiveSword.Name = "Inactive Sword";
            inactiveSword.Width = 1;
            inactiveSword.Height = 2;
            inactiveSword.Durability = 20;
            inactiveSword.MaximumItemLevel = 15;
            inactiveSword.IsActive = false;
            config.Items.Add(inactiveSword);

            merchant = setup.CreateNew<MonsterDefinition>();
            merchant.Number = 251;
            merchant.Designation = "Hanzo";
            merchant.ObjectKind = NpcObjectKind.PassiveNpc;
            merchant.MerchantStore = setup.CreateNew<ItemStorage>();
            config.Monsters.Add(merchant);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        Guid characterId;
        using (var playerContext = persistence.CreateNewPlayerContext(config))
        {
            var account = playerContext.CreateNew<Account>();
            account.LoginName = "hero";
            var character = playerContext.CreateNew<Character>();
            character.Name = "HeroDK";
            character.Inventory = playerContext.CreateNew<ItemStorage>();
            account.Characters.Add(character);
            await playerContext.SaveChangesAsync().ConfigureAwait(false);
            characterId = character.GetId();
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistence.CreateNewContext());
        source.Setup(s => s.GetAll<ItemDefinition>()).Returns([inactiveSword]);
        source.Setup(s => s.GetAll<MonsterDefinition>()).Returns([merchant]);

        var actor = new AdminActor(K3TestHostSetup.HostId, K3TestHostSetup.HostLogin, "panel", [AdminRoles.Administrator]);
        var executor = AdminOperationTestServices.CreateExecutor(actor: () => actor);
        var confirmations = new AdminChangeConfirmation(TimeProvider.System);
        var writeSettings = new AdminWriteSettings { ReadOnly = false };
        var login = new Mock<ILoginServer>();

        // 1. CharacterWriteOperations.AddItemAsync must refuse inactive item.
        var charOps = new CharacterWriteOperations(persistence, source.Object, login.Object, executor, confirmations, writeSettings);
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await charOps.AddItemAsync("HeroDK", inactiveSword.GetId(), 0, false, false, null, default, "Compensation item").ConfigureAwait(false));

        // 2. GremoryCaseAdminOperations.GiveAsync must refuse inactive item.
        var gremoryOps = new GremoryCaseAdminOperations(
            persistence,
            source.Object,
            executor,
            confirmations,
            writeSettings,
            NullLogger<GremoryCaseAdminOperations>.Instance);
        var gremoryGift = new GremoryCaseGiftDraft(
            Guid.NewGuid(),
            "hero",
            "HeroDK",
            0,
            58,
            0,
            false,
            false,
            0,
            0,
            7,
            null);
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await gremoryOps.GiveAsync(gremoryGift, "Compensation item", false, null, default).ConfigureAwait(false));

        // 3. ShopEditorOperations.SaveAsync must refuse stocking an inactive item.
        var shopOps = new ShopEditorOperations(source.Object, executor, confirmations, NullLogger<ShopEditorOperations>.Instance);
        var shopDraft = new ShopDraft(merchant.MerchantStore!);
        var shopItem = new ShopItemDraft
        {
            ItemSlot = 0,
            Definition = inactiveSword,
            Durability = 20,
        };
        shopDraft.Storage.Items.Add(shopItem);
        shopDraft.Record();
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await shopOps.SaveAsync(merchant.GetId(), shopDraft, default).ConfigureAwait(false));

        // 4. CashShopCatalogCheck flags inactive item.
        var cashPackage = new HNMO.Persistence.BasicModel.CashShopPackage
        {
            PackageSequence = 1,
            CoinType = CashShopCoinType.WCoinC,
            IsForSale = true,
            Products =
            {
                new HNMO.Persistence.BasicModel.CashShopProduct
                {
                    ProductSequence = 1,
                    PriceSequence = 1,
                    Price = 100,
                    Quantity = 1,
                    Duration = TimeSpan.Zero,
                    ItemDefinition = inactiveSword,
                },
            },
        };
        var cashConfig = new HNMO.Persistence.BasicModel.CashShopConfiguration { Packages = { cashPackage } };
        Assert.Multiple(() =>
        {
            Assert.That(CashShopCatalogCheck.IsSellable(cashPackage), Is.False);
            Assert.That(CashShopCatalogCheck.GetIssues(cashConfig, cashPackage), Is.Not.Empty);
        });

        // 5. GiftCodes.Validate and OnboardingStarterKit.Apply reject inactive items when config is supplied.
        var giftCode = new GiftCodeDefinition
        {
            Code = "CLASSIC1",
            Reward = new GiftCodeReward { Items = [new GiftCodeItem { Group = 0, Number = 58, Count = 1 }] },
        };
        var giftErrors = GiftCodes.Validate(new GiftCodes.CodeDraft(giftCode) { IsNew = true }, new HashSet<string>(StringComparer.Ordinal), TimeZoneInfo.Utc, config);
        Assert.That(giftErrors, Is.Not.Empty);

        var onboardingErrors = OnboardingStarterKit.Apply(
            new HNMO.GameLogic.PlugIns.Onboarding.OnboardingConfiguration { FileName = string.Empty },
            [],
            string.Empty,
            [new HNMO.GameLogic.PlugIns.Onboarding.StarterKitItem { Group = 0, Number = 58, Count = 1 }],
            config);
        Assert.That(onboardingErrors, Is.Not.Empty);
    }

    /// <summary>
    /// On Classic, the Content Activation page defaults to Version 0.97d, labels itself "Classic content",
    /// and allows toggling an inactive item back on via audited <see cref="ContentActivationOperations.SetActiveAsync"/>.
    /// </summary>
    [Test]
    public async Task ContentActivationPageInClassicModeTogglesSingleEntryOnAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        ItemDefinition unknownSword;
        using (var context = persistence.CreateNewContext())
        {
            config = context.CreateNew<GameConfiguration>();
            unknownSword = context.CreateNew<ItemDefinition>();
            unknownSword.Group = 0;
            unknownSword.Number = 59;
            unknownSword.Name = "Unknown Classic Sword";
            unknownSword.IntroducedIn = GameVersion.Unknown;
            unknownSword.IsActive = false;
            config.Items.Add(unknownSword);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var audit = new InMemoryAdminAuditRepository();
        var operations = new ContentActivationOperations(persistence, source.Object, AdminOperationTestServices.CreateExecutor(audit: audit), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
        var modal = new TestModalService(true);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddSingleton(operations);
        bunit.Services.AddSingleton<IModalService>(modal);
        bunit.Services.AddSingleton(Mock.Of<IToastService>());
        bunit.Services.AddSingleton(Mock.Of<ILogger<ContentActivation>>());
        bunit.Services.AddSingleton<LoadingOverlayService>();
        bunit.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = bunit.Render<ContentActivation>(parameters => parameters.Add(p => p.ClassicModeOverride, true));
        cut.WaitForState(() => cut.Markup.Contains("Unknown Classic Sword"), TimeSpan.FromSeconds(15));

        Assert.That(cut.Markup, Does.Contain("Classic content"));

        await cut.FindAll("tbody tr").Single(row => row.TextContent.Contains("Unknown Classic Sword"))
            .QuerySelector("input")!
            .ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true })
            .ConfigureAwait(false);
        await cut.FindAll("button").Single(b => b.TextContent == Resources.SaveChanges).ClickAsync().ConfigureAwait(false);

        cut.WaitForState(() => unknownSword.IsActive, TimeSpan.FromSeconds(15));
        Assert.That(unknownSword.IsActive, Is.True);
        Assert.That((await audit.ReadAsync(0, 20).ConfigureAwait(false)).Items.Single().Operation, Is.EqualTo("content_set_active"));
    }

    /// <summary>
    /// The host is told next to the switch that a quest to the next class holds back the later ones; other quests have no such text.
    /// </summary>
    /// <param name="culture">The language of the panel.</param>
    /// <param name="hint">The start of the text.</param>
    [TestCase("en", "The quests to the next class follow each other")]
    [TestCase("vi", "Các nhiệm vụ chuyển nghề nối tiếp nhau")]
    public async Task TheClassQuestsHaveAHintAsync(string culture, string hint)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var context = persistence.CreateNewContext())
        {
            config = context.CreateNew<GameConfiguration>();
            var npc = context.CreateNew<MonsterDefinition>();
            foreach (var (group, name) in new[] { ((short)0, "Class Quest"), ((short)20, "Other Quest") })
            {
                var quest = context.CreateNew<HNMO.DataModel.Configuration.Quests.QuestDefinition>();
                quest.Group = group;
                quest.Number = 1;
                quest.Name = name;
                npc.Quests.Add(quest);
            }

            config.Monsters.Add(npc);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var operations = new ContentActivationOperations(persistence, source.Object, AdminOperationTestServices.CreateExecutor(audit: new InMemoryAdminAuditRepository()), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddSingleton(operations);
        bunit.Services.AddSingleton<IModalService>(new TestModalService(true));
        bunit.Services.AddSingleton(Mock.Of<IToastService>());
        bunit.Services.AddSingleton(Mock.Of<ILogger<ContentActivation>>());
        bunit.Services.AddSingleton<LoadingOverlayService>();
        bunit.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = bunit.Render<ContentActivation>();
        cut.WaitForState(() => cut.FindAll("select").Count > 1, TimeSpan.FromSeconds(15));
        await cut.FindAll("select")[1].ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = nameof(ContentActivationType.Quests) }).ConfigureAwait(false);

        var rows = cut.FindAll("tbody tr");
        Assert.That(rows.Single(row => row.TextContent.Contains("Class Quest")).TextContent, Does.Contain(hint));
        Assert.That(rows.Single(row => row.TextContent.Contains("Other Quest")).TextContent, Does.Not.Contain(hint));
    }
}
