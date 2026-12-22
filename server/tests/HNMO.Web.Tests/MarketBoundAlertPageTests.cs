// <copyright file="MarketBoundAlertPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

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
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// K3 round 8: the admin market page's bound alerts. "Return to original account" asks first when that account also has
/// the payout (its own claim), and the activity log says so; a payout only marked by a claim reads "may still be in
/// progress".
/// </summary>
[TestFixture]
[NonParallelizable]
public class MarketBoundAlertPageTests
{
    /// <summary>
    /// The return of an item to a seller who also has the payout waits for a confirmation; confirmed, it is done once and
    /// logged as such. A marked payout shows the "may still be in progress" badge, a paid one the plain one.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AReturnToTheSellerWithThePayoutAsksFirstAsync()
    {
        var previous = CultureInfo.CurrentUICulture;
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-market-page-{Guid.NewGuid():N}.json");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration configuration;
            Guid sellerId;
            using (var setup = provider.CreateNewContext())
            {
                configuration = setup.CreateNew<GameConfiguration>();
                var plugin = setup.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(MarketPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = JsonSerializer.Serialize(new MarketConfiguration { FileName = file });
                configuration.PlugInConfigurations.Add(plugin);
                var account = setup.CreateNew<Account>();
                account.LoginName = "k3-seller";
                sellerId = account.GetId();
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            MarketStore.Open(file).Mutate(d =>
            {
                d.BoundAlerts.Add(new MarketBoundAlert
                {
                    Id = "buy:L1",
                    ReasonCode = "PayoutClaimed",
                    ListingId = "L1",
                    BuyerLogin = "k3-buyer",
                    SellerLogin = "k3-seller",
                    AtUtc = DateTime.UtcNow,
                    Delivery = new MarketPendingDelivery { Id = "buy:L1", RecipientLogin = "k3-buyer", Item = new MarketItemSnapshot { NameEn = "Sword", HeldByAccountId = sellerId, HeldByLogin = "k3-seller" }, ListingId = "L1" },
                    PayoutClaimedBy = "k3-seller",
                    SettledAtUtc = DateTime.UtcNow,
                    SettledBy = "admin1",
                });
                d.BoundAlerts.Add(new MarketBoundAlert
                {
                    Id = "buy:L2",
                    ReasonCode = "PayoutClaimed",
                    ListingId = "L2",
                    BuyerLogin = "k3-buyer",
                    SellerLogin = "k3-seller",
                    AtUtc = DateTime.UtcNow,
                    PayoutClaimedBy = "k3-seller",
                });
                d.PendingZen.Add(new MarketPendingZen { Id = "zen:L2", SellerLogin = "k3-seller", NetZen = 900, ListingId = "L2", ClaimId = "running-claim" });
                return (true, true);
            });

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            var executor = AdminOperationTestServices.CreateExecutor();
            var writes = new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton(Mock.Of<ILogger<Market>>());
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = context.Render<Market>();
            cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-market-bound-alert]"), Has.Count.EqualTo(2)), TimeSpan.FromSeconds(10));

            Assert.That(cut.FindAll("[data-market-bound-alert='buy:L2'] [data-payout-claim='in-progress']"), Has.Count.EqualTo(1), "a marked payout may still be in progress");
            Assert.That(cut.Find("[data-market-bound-alert='buy:L2']").TextContent, Does.Contain("(may still be in progress)"));
            Assert.That(cut.FindAll("[data-market-bound-alert='buy:L1'] [data-payout-claim='in-progress']"), Is.Empty);
            Assert.That(cut.Find("[data-market-bound-alert='buy:L1']").TextContent, Does.Contain("Payout already paid to k3-seller"));

            cut.FindAll("[data-market-bound-alert='buy:L1'] button").First(b => b.TextContent.Contains("Return to original account", StringComparison.Ordinal)).Click();
            cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-market-confirm-return='buy:L1']"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));
            Assert.That(MarketStore.Open(file).Read(d => d.BoundAlerts.Single(a => a.Id == "buy:L1").ItemReturnedTo), Is.Empty, "nothing is returned before the confirmation");

            cut.Find("[data-market-confirm-return='buy:L1'] button.btn-danger").Click();
            cut.WaitForAssertion(() => Assert.That(MarketStore.Open(file).Read(d => d.BoundAlerts.Single(a => a.Id == "buy:L1").ItemReturnedTo), Is.EqualTo("k3-seller")), TimeSpan.FromSeconds(10));
            var logged = ActivityLogStore.Open().Query(new ActivityLogQuery { Kind = ActivityKind.Trade, MaxResults = 50 });
            Assert.That(logged.Any(e => e.Details.Contains("listing L1 to k3-seller, who ALSO has the payout", StringComparison.Ordinal)), Is.True, "the activity log says the recipient also has the payout");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }
}
