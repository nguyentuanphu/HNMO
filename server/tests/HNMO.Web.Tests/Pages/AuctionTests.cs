// <copyright file="AuctionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

/// <summary>bUnit tests for <see cref="Auction"/>.</summary>
[TestFixture]
public sealed class AuctionTests
{
    [Test]
    public void RendersConfiguration_UpdatesBannedItems_AndSavesWithToast()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var cfgCtx = provider.CreateNewConfigurationContext();
        var config = cfgCtx.CreateNew<GameConfiguration>();
        var plugInCfg = cfgCtx.CreateNew<PlugInConfiguration>();
        plugInCfg.TypeId = typeof(ItemAuctionPlugIn).GUID;
        plugInCfg.IsActive = true;
        plugInCfg.CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new AuctionConfiguration
        {
            FeePercent = 7.5,
            MinBidStepPercent = 10,
            MinBidStepAbsolute = 500,
            LastMinuteExtensionSeconds = 45,
            BannedItems = ["14:13", "14:14"],
        });
        config.PlugInConfigurations.Add(plugInCfg);

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(d => d.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>()))
            .Returns(ValueTask.FromResult(config));
        var pluginOps = new PluginWriteOperations(
            provider,
            dataSource.Object,
            new PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null),
            HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        var toast = new Mock<IToastService>();
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(pluginOps);
        ctx.Services.AddSingleton(toast.Object);

        var cut = ctx.Render<Auction>();
        Assert.That(cut.Markup, Does.Contain("Fee 7.5%, step 10%/500, ext 45s"));
        Assert.That(cut.Markup, Does.Contain("No auctions recorded yet."));

        var banned = cut.Find("#auction-banned");
        Assert.That(banned.GetAttribute("value") ?? banned.TextContent, Does.Contain("14:13"));

        banned.Change("12:15\n14:16");
        cut.Find("#auc-safezone").Change(false);
        cut.Find("button.btn-primary").Click();

        cut.WaitForAssertion(() => toast.Verify(t => t.ShowSuccess(It.IsAny<string>()), Times.Once));

        using var verifyCtx = provider.CreateNewConfigurationContext();
        var savedCfg = verifyCtx.GetAsync<GameConfiguration>().AsTask().GetAwaiter().GetResult().First()
            .PlugInConfigurations.First(p => p.TypeId == typeof(ItemAuctionPlugIn).GUID);
        var parsed = System.Text.Json.JsonSerializer.Deserialize<AuctionConfiguration>(savedCfg.CustomConfiguration!);
        Assert.That(parsed, Is.Not.Null);
        Assert.That(parsed!.BannedItems, Is.EqualTo(new[] { "12:15", "14:16" }));
        Assert.That(parsed.SafeZoneOnly, Is.False);
    }

    [Test]
    public void RendersDefaultsWhenPlugInConfigurationMissing()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var cfgCtx = provider.CreateNewConfigurationContext();
        _ = cfgCtx.CreateNew<GameConfiguration>();

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton((PluginWriteOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PluginWriteOperations)));
        ctx.Services.AddSingleton(Mock.Of<IToastService>());

        var cut = ctx.Render<Auction>();
        Assert.That(cut.FindAll("#auction-banned"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#auc-zen"), Has.Count.EqualTo(1));
    }
}
