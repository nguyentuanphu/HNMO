// <copyright file="HolidayGiftsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.HolidayGifts;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Tests for <see cref="HolidayGifts"/> page (as-110), Classic filtering, empty box guard,
/// and <see cref="GiftBoxAudienceKind.Online"/>.
/// </summary>
[TestFixture]
public sealed class HolidayGiftsTests
{
    [Test]
    public void Catalog_ExcludesEvomon_And_ClassicFiltersOutNon097d()
    {
        Assert.That(HolidayGiftsPlugIn.Catalog.Any(c => c.Key.Contains("evomon", StringComparison.OrdinalIgnoreCase)), Is.False);
        var classic = HolidayGiftsPlugIn.Catalog.Where(c => c.InClassic).Select(c => c.Key).ToArray();
        Assert.That(classic, Does.Contain("firecracker"));
        Assert.That(classic, Does.Contain("olive_of_love"));
        Assert.That(classic, Does.Not.Contain("lucky_pouch_blue"));
        Assert.That(classic, Does.Not.Contain("gm_gift"));
        Assert.That(classic, Does.Not.Contain("christmas_star"));
    }

    [Test]
    public void HolidayGiftsPage_RendersRows_AllOffByDefault_And_DisablesEmptyBoxSwitch()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var cfgCtx = provider.CreateNewConfigurationContext();
        var config = cfgCtx.CreateNew<GameConfiguration>();
        var firecracker = cfgCtx.CreateNew<ItemDefinition>();
        firecracker.Group = 14;
        firecracker.Number = 63;
        firecracker.Name = "Firecracker";
        var drop = cfgCtx.CreateNew<ItemDropItemGroup>();
        drop.SourceItemLevel = 0;
        drop.Chance = 1.0;
        firecracker.DropItems.Add(drop);
        config.Items.Add(firecracker);

        // Box of Luck (14,11) with +0 (50% items, 100% 10,000 zen fallback)
        var box11 = cfgCtx.CreateNew<ItemDefinition>();
        box11.Group = 14;
        box11.Number = 11;
        box11.Name = "Box of Luck";
        var box0Item = cfgCtx.CreateNew<ItemDropItemGroup>();
        box0Item.SourceItemLevel = 0;
        box0Item.Chance = 0.5;
        box11.DropItems.Add(box0Item);
        var box0Zen = cfgCtx.CreateNew<ItemDropItemGroup>();
        box0Zen.SourceItemLevel = 0;
        box0Zen.Chance = 1.0;
        box0Zen.ItemType = SpecialItemType.Money;
        box0Zen.MoneyAmount = 10000;
        box11.DropItems.Add(box0Zen);
        config.Items.Add(box11);

        var plugInCfg = cfgCtx.CreateNew<PlugInConfiguration>();
        plugInCfg.TypeId = typeof(HolidayGiftsPlugIn).GUID;
        plugInCfg.IsActive = true;
        config.PlugInConfigurations.Add(plugInCfg);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IDataSource<GameConfiguration>>(new FakeDataSource(config, cfgCtx));
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton<IEnumerable<IGameServer>>([]);
        ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<HolidayGifts>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<HolidayGifts>.Instance);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton((PluginWriteOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PluginWriteOperations)));
        ctx.Services.AddSingleton((GiftBoxAdminOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GiftBoxAdminOperations)));
        ctx.Services.AddSingleton((LiveGameOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(LiveGameOperations)));

        var cut = ctx.Render<HolidayGifts>();
        var rows = cut.FindAll("#holiday-gifts-table tbody tr");
        Assert.That(rows, Has.Count.GreaterThanOrEqualTo(10));

        // Firecracker has drops -> switch enabled, unchecked by default
        var fcSwitch = cut.Find("tr[data-gift-key='firecracker'] input[type='checkbox']");
        Assert.That(fcSwitch.HasAttribute("disabled"), Is.False);
        Assert.That(fcSwitch.HasAttribute("checked"), Is.False);

        // Olive of Love (14,11 +4) has no drops -> switch disabled; Box of Luck shows "else" fallback; level-specific 72px icon
        var oliveSwitch = cut.Find("tr[data-gift-key='olive_of_love'] input[type='checkbox']");
        Assert.That(oliveSwitch.HasAttribute("disabled"), Is.True);
        Assert.That(cut.Markup, Does.Contain("50% items, else 10,000 zen"));
        Assert.That(cut.Markup, Does.Not.Contain("100% 10,000 zen"));
        Assert.That(cut.Markup, Does.Contain("item_14_11_4.png"));
        Assert.That(cut.Markup, Does.Contain("width:72px;height:72px"));
    }

    [Test]
    public void SaveAsync_WhenEntryMissing_SavesRepeatedly_AndKeepsTwoMapsOnReload()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var cfgCtx = provider.CreateNewConfigurationContext();
        var config = cfgCtx.CreateNew<GameConfiguration>();
        var firecracker = cfgCtx.CreateNew<ItemDefinition>();
        firecracker.Group = 14;
        firecracker.Number = 63;
        firecracker.Name = "Firecracker";
        var drop = cfgCtx.CreateNew<ItemDropItemGroup>();
        drop.SourceItemLevel = 0;
        drop.Chance = 0.05;
        var jewel = cfgCtx.CreateNew<ItemDefinition>();
        jewel.Group = 14;
        jewel.Number = 13;
        jewel.Name = "Jewel of Bless";
        drop.PossibleItems.Add(jewel);
        firecracker.DropItems.Add(drop);

        var zen = cfgCtx.CreateNew<ItemDropItemGroup>();
        zen.SourceItemLevel = 0;
        zen.Chance = 0.95;
        zen.ItemType = SpecialItemType.Money;
        zen.MoneyAmount = 5000;
        firecracker.DropItems.Add(zen);
        config.Items.Add(firecracker);

        var map0 = cfgCtx.CreateNew<GameMapDefinition>();
        map0.Number = 0;
        map0.Name = "Lorencia";
        map0.IsActive = true;
        config.Maps.Add(map0);

        var map2 = cfgCtx.CreateNew<GameMapDefinition>();
        map2.Number = 2;
        map2.Name = "Devias";
        map2.IsActive = true;
        config.Maps.Add(map2);

        // PlugInConfiguration intentionally missing!
        var dataSource = new FakeDataSource(config, cfgCtx);

        var writes = new PluginWriteOperations(
            provider,
            dataSource,
            new HNMO.PlugIns.PlugInManager([], NullLoggerFactory.Instance, null, null),
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IDataSource<GameConfiguration>>(dataSource);
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton<IEnumerable<IGameServer>>([]);
        ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<HolidayGifts>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<HolidayGifts>.Instance);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(writes);
        ctx.Services.AddSingleton((GiftBoxAdminOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GiftBoxAdminOperations)));
        ctx.Services.AddSingleton((LiveGameOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(LiveGameOperations)));

        var cut = ctx.Render<HolidayGifts>();
        // Summary built dynamically from DropItems
        Assert.That(cut.Markup, Does.Contain("5% jewel"));
        Assert.That(cut.Markup, Does.Contain("5,000 zen"));

        // Enable firecracker and select two maps
        cut.Find("tr[data-gift-key='firecracker'] input[type='checkbox']").Change(true);
        cut.FindAll("tr[data-gift-key='firecracker'] details input[type='checkbox']")[0].Change(true);
        cut.FindAll("tr[data-gift-key='firecracker'] details input[type='checkbox']")[1].Change(true);

        // First save creates the missing PlugInConfiguration without disposing the shared context
        cut.Find("#holiday-gifts-save").Click();
        Assert.That(cut.Find("#holiday-gifts-status").TextContent, Does.Contain("saved"));
        Assert.That(dataSource.DisposedCount, Is.EqualTo(0));

        // Second save on the same page succeeds
        cut.Find("tr[data-gift-key='firecracker'] input[type='number']").Change("4.5");
        cut.Find("#holiday-gifts-save").Click();
        Assert.That(cut.Find("#holiday-gifts-status").TextContent, Does.Contain("saved"));

        // Reload page -> value and both maps persist
        var cut2 = ctx.Render<HolidayGifts>();
        Assert.That(cut2.Find("tr[data-gift-key='firecracker'] input[type='checkbox']").HasAttribute("checked"), Is.True);
        Assert.That(cut2.Find("tr[data-gift-key='firecracker'] input[type='number']").GetAttribute("value"), Is.EqualTo("4.5"));
        var reloadedMaps = cut2.FindAll("tr[data-gift-key='firecracker'] details input[type='checkbox']");
        Assert.That(reloadedMaps[0].HasAttribute("checked"), Is.True);
        Assert.That(reloadedMaps[1].HasAttribute("checked"), Is.True);
    }

    [Test]
    public void HolidayGiftsPage_Vietnamese_UsesConsistentNames_And_LevelLinks()
    {
        var previousUi = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var vi = System.Globalization.CultureInfo.GetCultureInfo("vi");
            System.Globalization.CultureInfo.CurrentUICulture = vi;

            var provider = new InMemoryPersistenceContextProvider();
            using var cfgCtx = provider.CreateNewConfigurationContext();
            var config = cfgCtx.CreateNew<GameConfiguration>();
            var box11 = cfgCtx.CreateNew<ItemDefinition>();
            box11.Group = 14;
            box11.Number = 11;
            box11.Name = "Box of Luck";
            config.Items.Add(box11);

            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IDataSource<GameConfiguration>>(new FakeDataSource(config, cfgCtx));
            ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
            ctx.Services.AddSingleton<IEnumerable<IGameServer>>([]);
            ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<HolidayGifts>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<HolidayGifts>.Instance);
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton((PluginWriteOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PluginWriteOperations)));
            ctx.Services.AddSingleton((GiftBoxAdminOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GiftBoxAdminOperations)));
            ctx.Services.AddSingleton((LiveGameOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(LiveGameOperations)));

            var cut = ctx.Render<HolidayGifts>();
            Assert.That(cut.Markup, Does.Contain("Ngôi sao may mắn"));
            Assert.That(cut.Markup, Does.Not.Contain("Ngôi sao Giáng sinh"));
            var starHref = cut.Find("tr[data-gift-key='star_of_sacred_birth'] a[href*='edit-item-drops']").GetAttribute("href");
            Assert.That(starHref, Does.Contain("level=1"));
            var oliveHref = cut.Find("tr[data-gift-key='olive_of_love'] a[href*='edit-item-drops']").GetAttribute("href");
            Assert.That(oliveHref, Does.Contain("level=4"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previousUi;
        }
    }

    [Test]
    public void ValidateRows_RejectsOutOfRangeRatesAndReversedDates_AllowsZeroAndHundred()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var cfgCtx = provider.CreateNewConfigurationContext();
        var config = cfgCtx.CreateNew<GameConfiguration>();
        var firecracker = cfgCtx.CreateNew<ItemDefinition>();
        firecracker.Group = 14;
        firecracker.Number = 63;
        firecracker.Name = "Firecracker";
        var drop = cfgCtx.CreateNew<ItemDropItemGroup>();
        drop.SourceItemLevel = 0;
        drop.Chance = 1.0;
        firecracker.DropItems.Add(drop);
        config.Items.Add(firecracker);

        var dataSource = new FakeDataSource(config, cfgCtx);
        var writes = new PluginWriteOperations(
            provider,
            dataSource,
            new HNMO.PlugIns.PlugInManager([], NullLoggerFactory.Instance, null, null),
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IDataSource<GameConfiguration>>(dataSource);
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton<IEnumerable<IGameServer>>([]);
        ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<HolidayGifts>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<HolidayGifts>.Instance);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(writes);
        ctx.Services.AddSingleton((GiftBoxAdminOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GiftBoxAdminOperations)));
        ctx.Services.AddSingleton((LiveGameOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(LiveGameOperations)));

        var cut = ctx.Render<HolidayGifts>();
        cut.Find("tr[data-gift-key='firecracker'] input[type='checkbox']").Change(true);

        // Rate > 100 and < 0 are rejected.
        cut.Find("tr[data-gift-key='firecracker'] input[type='number']").Change("101");
        cut.Find("#holiday-gifts-save").Click();
        Assert.That(cut.Find("#holiday-gifts-error").TextContent, Does.Contain("highlighted"));
        Assert.That(cut.Find("tr[data-gift-key='firecracker']").TextContent, Does.Contain("between 0 and 100"));

        cut.Find("tr[data-gift-key='firecracker'] input[type='number']").Change("-1");
        cut.Find("#holiday-gifts-save").Click();
        Assert.That(cut.Find("tr[data-gift-key='firecracker']").TextContent, Does.Contain("between 0 and 100"));

        // LastDay before FirstDay is rejected.
        cut.Find("tr[data-gift-key='firecracker'] input[type='number']").Change("0");
        cut.FindAll("tr[data-gift-key='firecracker'] input[type='date']")[0].Change("2026-12-26");
        cut.FindAll("tr[data-gift-key='firecracker'] input[type='date']")[1].Change("2026-12-25");
        cut.Find("#holiday-gifts-save").Click();
        Assert.That(cut.Find("tr[data-gift-key='firecracker']").TextContent, Does.Contain("cannot be before first day"));

        // Valid 100% and valid dates save cleanly.
        cut.Find("tr[data-gift-key='firecracker'] input[type='number']").Change("100");
        cut.FindAll("tr[data-gift-key='firecracker'] input[type='date']")[1].Change("2026-12-26");
        cut.Find("#holiday-gifts-save").Click();
        Assert.That(cut.Find("#holiday-gifts-status").TextContent, Does.Contain("saved"));
    }

    [Test]
    public async Task GiveNow_AsksConfirmationFirst_CancelSendsNothing_ConfirmSendsOnceAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var cfgCtx = provider.CreateNewConfigurationContext();
        var config = cfgCtx.CreateNew<GameConfiguration>();
        var firecracker = cfgCtx.CreateNew<ItemDefinition>();
        firecracker.Group = 14;
        firecracker.Number = 63;
        firecracker.Width = 1;
        firecracker.Height = 1;
        firecracker.Durability = 1;
        firecracker.IsActive = true;
        firecracker.Name = "Firecracker";
        config.Items.Add(firecracker);

        // Season 9 catalog item appears when its ItemDefinition exists.
        var s9Box = cfgCtx.CreateNew<ItemDefinition>();
        s9Box.Group = 14;
        s9Box.Number = 254;
        s9Box.Name = "Henchmen Box";
        config.Items.Add(s9Box);

        using (var accCtx = provider.CreateNewPlayerContext(config))
        {
            var acc = accCtx.CreateNew<HNMO.DataModel.Entities.Account>();
            acc.LoginName = "alice";
            await accCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var login = new Moq.Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync())
            .Returns(ValueTask.FromResult(new Dictionary<string, byte> { ["alice"] = 1 }));

        var dataSource = new FakeDataSource(config, cfgCtx);
        var giftOps = new GiftBoxAdminOperations(
            provider,
            dataSource,
            login.Object,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false },
            TimeProvider.System,
            new InMemoryHnmoPlayerStateRowBackend());

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IDataSource<GameConfiguration>>(dataSource);
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton<IEnumerable<IGameServer>>([]);
        ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<HolidayGifts>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<HolidayGifts>.Instance);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton((PluginWriteOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PluginWriteOperations)));
        ctx.Services.AddSingleton(giftOps);
        ctx.Services.AddSingleton((LiveGameOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(LiveGameOperations)));

        var cut = ctx.Render<HolidayGifts>();
        Assert.That(cut.FindAll("tr[data-gift-key='s9_henchmen']"), Has.Count.EqualTo(1));

        // Clicking Give now opens confirmation box without sending yet.
        cut.Find("tr[data-gift-key='firecracker'] button.btn-outline-primary").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#holiday-give-confirm-box"), Has.Count.EqualTo(1)));
        var confirmBox = cut.Find("#holiday-give-confirm-box");
        Assert.That(confirmBox.TextContent, Does.Contain("1 online player(s)"));

        // Cancel closes box without sending.
        confirmBox.QuerySelector("button.btn-outline-secondary")!.Click();
        Assert.That(cut.FindAll("#holiday-give-confirm-box"), Is.Empty);

        // Give now -> Confirm sends once and clears confirmation box.
        cut.Find("tr[data-gift-key='firecracker'] button.btn-outline-primary").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#holiday-give-confirm-btn"), Has.Count.EqualTo(1)));
        cut.Find("#holiday-give-confirm-btn").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#holiday-give-confirm-box"), Is.Empty));
        Assert.That(cut.Find("#holiday-gifts-status").TextContent, Does.Contain("Sent Firecracker to 1 online player(s)"));
    }

    [Test]
    public void OwnSeason_HidesNonClassicItemsInClassic_And_HidesInactiveMapsAndMissingS9Items()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var cfgCtx = provider.CreateNewConfigurationContext();
        var config = cfgCtx.CreateNew<GameConfiguration>();
        var activeMap = cfgCtx.CreateNew<GameMapDefinition>();
        activeMap.Number = 0;
        activeMap.Name = "Lorencia";
        activeMap.IsActive = true;
        config.Maps.Add(activeMap);

        var inactiveMap = cfgCtx.CreateNew<GameMapDefinition>();
        inactiveMap.Number = 79;
        inactiveMap.Name = "Loren Market (Off)";
        inactiveMap.IsActive = false;
        config.Maps.Add(inactiveMap);

        var firecracker = cfgCtx.CreateNew<ItemDefinition>();
        firecracker.Group = 14;
        firecracker.Number = 63;
        firecracker.Name = "Firecracker";
        config.Items.Add(firecracker);

        var s9Box = cfgCtx.CreateNew<ItemDefinition>();
        s9Box.Group = 14;
        s9Box.Number = 254;
        s9Box.Name = "Henchmen Box";
        config.Items.Add(s9Box);

        var dataSource = new FakeDataSource(config, cfgCtx);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IDataSource<GameConfiguration>>(dataSource);
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton<IEnumerable<IGameServer>>([]);
        ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<HolidayGifts>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<HolidayGifts>.Instance);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton((PluginWriteOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PluginWriteOperations)));
        ctx.Services.AddSingleton((GiftBoxAdminOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GiftBoxAdminOperations)));
        ctx.Services.AddSingleton((LiveGameOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(LiveGameOperations)));

        HolidayGifts.ClassicOverrideForTests = () => true;
        try
        {
            var classicCut = ctx.Render<HolidayGifts>();
            Assert.That(classicCut.FindAll("tr[data-gift-key='firecracker']"), Has.Count.EqualTo(1));
            Assert.That(classicCut.FindAll("tr[data-gift-key='christmas_star']"), Is.Empty);
            Assert.That(classicCut.FindAll("tr[data-gift-key='s9_henchmen']"), Is.Empty);

            var mapSpans = classicCut.FindAll("tr[data-gift-key='firecracker'] details label span").Select(e => e.TextContent).ToArray();
            Assert.That(mapSpans, Is.EqualTo(new[] { "Lorencia" }));
        }
        finally
        {
            HolidayGifts.ClassicOverrideForTests = null;
        }
    }

    private sealed class FakeDataSource(GameConfiguration config, IContext? sharedContext = null) : IDataSource<GameConfiguration>
    {
        public int DisposedCount { get; private set; }

        public ValueTask<GameConfiguration> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default) => ValueTask.FromResult(config);
        public ValueTask DiscardChangesAsync() => ValueTask.CompletedTask;
        public ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IContext>(new TrackingContext(sharedContext ?? new InMemoryPersistenceContextProvider().CreateNewConfigurationContext(), () => this.DisposedCount++));
        public ValueTask ForceDiscardChangesAsync() => ValueTask.CompletedTask;
        ValueTask<object> IDataSource.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken) => ValueTask.FromResult<object>(config);
        public bool IsSupporting(Type type) => type == typeof(GameConfiguration);
        public ValueTask InvalidateAsync() => ValueTask.CompletedTask;
        IEnumerable<T> IDataSource.GetAll<T>() => [];
        System.Collections.IEnumerable IDataSource.GetAll(Type type) => Array.Empty<object>();
        HNMO.Persistence.IIdentifiable? IDataSource.Get(Guid id) => null;
        public void Dispose() { }
    }

    private sealed class TrackingContext(IContext inner, Action onDispose) : IContext
    {
        public bool HasChanges => inner.HasChanges;
        public T CreateNew<T>(params object?[] args) where T : class => inner.CreateNew<T>(args);
        public object CreateNew(Type type, params object?[] args) => inner.CreateNew(type, args);
        public ValueTask<bool> DeleteAsync<T>(T obj) where T : class => inner.DeleteAsync(obj);
        public Task<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default) where T : class => inner.GetByIdAsync<T>(id, cancellationToken);
        public Task<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default) => inner.GetByIdAsync(id, type, cancellationToken);
        public ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default) where T : class => inner.GetAsync<T>(cancellationToken);
        public ValueTask<System.Collections.IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default) => inner.GetAsync(type, cancellationToken);
        public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);
        public IDisposable SuspendChangeNotifications() => inner.SuspendChangeNotifications();
        public bool Detach(object item) => inner.Detach(item);
        public void Attach(object item) => inner.Attach(item);
        public bool IsSupporting(Type type) => inner.IsSupporting(type);
        public void Dispose()
        {
            onDispose();
            inner.Dispose();
        }
    }
}
