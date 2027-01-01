// <copyright file="Row147ExistingServersUpdateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using NUnit.Framework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Verifies <see cref="Row147ExistingServersUpdatePlugInSeason6"/> updates existing databases once
/// without overwriting host choices on a second start.
/// </summary>
[TestFixture]
public class Row147ExistingServersUpdateTests
{
    /// <summary>Verifies old DB gets updated flags and untouched /auction enabled, and second start changes nothing.</summary>
    [Test]
    public async Task ExistingDatabase_AppliesUpdateOnce_AndSecondStartChangesNothingAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var ctx = provider.CreateNewContext();
        var config = ctx.CreateNew<BasicModel.GameConfiguration>();

        var targets = new (byte Group, short Number)[]
        {
            (13, 125),
            (14, 91),
            (14, 96),
            (14, 162),
            (14, 163),
            (14, 169),
        };

        foreach (var (group, number) in targets)
        {
            var item = ctx.CreateNew<BasicModel.ItemDefinition>();
            item.Group = group;
            item.Number = number;
            item.IsTradable = true;
            item.IsDroppable = true;
            item.IsStorable = true;
            item.IsSellableToNpc = true;
            item.IsPersonalStoreSellable = true;
            item.IsRepairable = true;
            config.Items.Add(item);
        }

        var auctionFeature = ctx.CreateNew<BasicModel.PlugInConfiguration>();
        auctionFeature.TypeId = typeof(ItemAuctionPlugIn).GUID;
        auctionFeature.IsActive = true;
        config.PlugInConfigurations.Add(auctionFeature);

        var auctionCmd = ctx.CreateNew<BasicModel.PlugInConfiguration>();
        auctionCmd.TypeId = typeof(AuctionChatCommandPlugIn).GUID;
        auctionCmd.IsActive = false;
        config.PlugInConfigurations.Add(auctionCmd);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        var updatePlugIn = new Row147ExistingServersUpdatePlugInSeason6();
        await updatePlugIn.ApplyUpdateAsync(ctx, config).ConfigureAwait(false);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            foreach (var (group, number) in targets)
            {
                var item = config.Items.Single(i => i.Group == group && i.Number == number);
                Assert.That(item.IsTradable, Is.False, $"{group}:{number} IsTradable");
                Assert.That(item.IsDroppable, Is.False, $"{group}:{number} IsDroppable");
                Assert.That(item.IsSellableToNpc, Is.False, $"{group}:{number} IsSellableToNpc");
                Assert.That(item.IsPersonalStoreSellable, Is.False, $"{group}:{number} IsPersonalStoreSellable");
                Assert.That(item.IsRepairable, Is.False, $"{group}:{number} IsRepairable");
                if (group == 14 && number is 162 or 163)
                {
                    Assert.That(item.IsStorable, Is.False, $"{group}:{number} IsStorable");
                }
            }

            Assert.That(auctionCmd.IsActive, Is.True);
        });

        // Simulate host turning /auction off after the first update -> second start must NOT re-enable it.
        auctionCmd.IsActive = false;
        await updatePlugIn.ApplyUpdateAsync(ctx, config).ConfigureAwait(false);
        Assert.That(auctionCmd.IsActive, Is.False);
    }
}
