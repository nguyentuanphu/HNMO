// <copyright file="ItemTraceDropAlertTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// S2: Item trace page shows <see cref="ItemTraceRegistry.WrittenCount"/> and <see cref="ItemTraceRegistry.DroppedCount"/>,
/// and the admin layout shows a clear warning whenever trace records were dropped since start.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ItemTraceDropAlertTests
{
    [SetUp]
    public void SetUp()
    {
        ItemTraceRegistry.ResetForTests();
        ItemTraceRegistry.RetryDelays = [];
    }

    [TearDown]
    public void TearDown()
    {
        ItemTraceRegistry.ResetForTests();
    }

    /// <summary>Item trace page displays WrittenCount and DroppedCount, and shows the alert when records are dropped.</summary>
    [Test]
    public async Task ItemTracePageShowsWrittenAndDroppedCountsAndAlertWhenDroppedAsync()
    {
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.MonsterDrop, "test", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "Mob"));
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        ItemTraceRegistry.Configure(new FailingTraceStore());
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.MonsterDrop, "fail", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "Mob"));
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        Assert.That(ItemTraceRegistry.WrittenCount, Is.EqualTo(1));
        Assert.That(ItemTraceRegistry.DroppedCount, Is.EqualTo(1));

        using var ctx = BuildContext(AdminPolicies.Administrator);
        var cut = ctx.Render<ItemTrace>();
        Assert.That(cut.Find("#it-written-count").TextContent, Is.EqualTo("1"));
        Assert.That(cut.Find("#it-dropped-count").TextContent, Is.EqualTo("1"));
        Assert.That(cut.Find("#it-trace-drop-alert").TextContent, Does.Contain("1 item trace record(s) were dropped"));
    }

    /// <summary>Admin layout shows a clear EN/VI warning banner for administrators when records were dropped since start.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedText">The expected warning fragment.</param>
    [TestCase("en", "Item trace warning: 1 trace record(s) were dropped")]
    [TestCase("vi", "Cảnh báo truy vết vật phẩm: Đã mất 1 bản ghi truy vết")]
    public async Task MainLayoutShowsDropWarningForAdminWhenRecordsDroppedAsync(string cultureName, string expectedText)
    {
        ItemTraceRegistry.Configure(new FailingTraceStore());
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.MonsterDrop, "fail", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "Mob"));
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(ItemTraceRegistry.DroppedCount, Is.EqualTo(1));

        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;

            using var ctx = BuildContext(AdminPolicies.Administrator);
            var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.Find("#item-trace-drop-banner").TextContent, Does.Contain(expectedText));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>Negative control: when no records are dropped (or user is not admin), no drop warning banner is rendered.</summary>
    [Test]
    public async Task NegativeControl_NoDropWarningWhenZeroDroppedOrNotAdminAsync()
    {
        Assert.That(ItemTraceRegistry.DroppedCount, Is.EqualTo(0));

        using (var adminCtx = BuildContext(AdminPolicies.Administrator))
        {
            var traceCut = adminCtx.Render<ItemTrace>();
            Assert.That(traceCut.Find("#it-dropped-count").TextContent, Is.EqualTo("0"));
            Assert.That(traceCut.FindAll("#it-trace-drop-alert"), Is.Empty);

            var layoutCut = adminCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(layoutCut.FindAll("#item-trace-drop-banner"), Is.Empty);
        }

        ItemTraceRegistry.Configure(new FailingTraceStore());
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.MonsterDrop, "fail", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "Mob"));
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        using (var viewerCtx = BuildContext(AdminPolicies.Viewer))
        {
            var layoutCut = viewerCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(layoutCut.FindAll("#item-trace-drop-banner"), Is.Empty);
        }
    }

    private static BunitContext BuildContext(string policy)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton(Mock.Of<IJSRuntime>());
        ctx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        ctx.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        ctx.ComponentFactories.AddStub<NavMenu>();
        ctx.ComponentFactories.AddStub<LoginDisplay>();
        ctx.ComponentFactories.AddStub<ConfigurationSearch>();
        ctx.ComponentFactories.AddStub<CreationPanel>();
        ctx.ComponentFactories.AddStub<SeasonSwitcher>();
        ctx.ComponentFactories.AddStub<LanguageSwitch>();
        ctx.ComponentFactories.AddStub<HostClock>();
        ctx.ComponentFactories.AddStub<HostUpdateBanner>();
        ctx.ComponentFactories.AddStub<ToastContainer>();
        ctx.ComponentFactories.AddStub<ModalContainer>();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        ctx.Services.AddSingleton(serverProvider.Object);
        ctx.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        ctx.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        ctx.Services.AddSingleton(new HttpClient());
        ctx.AddAuthorization().SetAuthorized("user").SetPolicies(policy);
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }

    private sealed class FailingTraceStore : IItemTraceStore
    {
        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Simulated DB write failure.");

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<ItemOriginRecord?>(null);

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);
    }
}
