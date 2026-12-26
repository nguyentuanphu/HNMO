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

        // Box of Luck (14,11) with NO drop groups -> empty box
        var box11 = cfgCtx.CreateNew<ItemDefinition>();
        box11.Group = 14;
        box11.Number = 11;
        box11.Name = "Box of Luck";
        config.Items.Add(box11);

        var plugInCfg = cfgCtx.CreateNew<PlugInConfiguration>();
        plugInCfg.TypeId = typeof(HolidayGiftsPlugIn).GUID;
        plugInCfg.IsActive = true;
        config.PlugInConfigurations.Add(plugInCfg);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IDataSource<GameConfiguration>>(new FakeDataSource(config));
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton<IEnumerable<IGameServer>>([]);
        ctx.Services.AddSingleton<ILoginServer>((ILoginServer)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(FakeLoginServer)));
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

        // Olive of Love (14,11 +4) has no drops -> switch disabled
        var oliveSwitch = cut.Find("tr[data-gift-key='olive_of_love'] input[type='checkbox']");
        Assert.That(oliveSwitch.HasAttribute("disabled"), Is.True);
    }

    private sealed class FakeDataSource(GameConfiguration config) : IDataSource<GameConfiguration>
    {
        public ValueTask<GameConfiguration> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default) => ValueTask.FromResult(config);
        public ValueTask DiscardChangesAsync() => ValueTask.CompletedTask;
        public ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IContext>(new InMemoryPersistenceContextProvider().CreateNewConfigurationContext());
        public ValueTask ForceDiscardChangesAsync() => ValueTask.CompletedTask;
        ValueTask<object> IDataSource.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken) => ValueTask.FromResult<object>(config);
        public bool IsSupporting(Type type) => type == typeof(GameConfiguration);
        public ValueTask InvalidateAsync() => ValueTask.CompletedTask;
        IEnumerable<T> IDataSource.GetAll<T>() => [];
        System.Collections.IEnumerable IDataSource.GetAll(Type type) => Array.Empty<object>();
        HNMO.Persistence.IIdentifiable? IDataSource.Get(Guid id) => null;
        public void Dispose() { }
    }

    private sealed class FakeLoginServer : ILoginServer
    {
        public ValueTask<bool> TryReserveAccountAsync(string accountName, int reservationId) => ValueTask.FromResult(true);
        public ValueTask ReleaseAccountReservationAsync(string accountName, int reservationId) => ValueTask.CompletedTask;
        public Task<bool> TryLoginAsync(string accountName, byte serverId) => Task.FromResult(true);
        public ValueTask LogOffAsync(string accountName, byte serverId) => ValueTask.CompletedTask;
        public ValueTask<Dictionary<string, byte>> GetSnapshotAsync() => ValueTask.FromResult(new Dictionary<string, byte>());
    }
}
