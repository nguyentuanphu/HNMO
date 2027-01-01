// <copyright file="Row147FixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for Row 147 fixes.
/// </summary>
[TestFixture]
public class Row147FixesTests
{
    /// <summary>Point 2: TeleportAsync aborts if the player's map changed while waiting.</summary>
    [Test]
    public async Task TeleportAsync_WhenMapChangesDuringDelay_DoesNotMoveOnNewMapAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var setupCtx = persistence.CreateNewContext();
        var gameConfig = setupCtx.CreateNew<BasicModel.GameConfiguration>();
        gameConfig.MaximumLevel = 400;

        var mapDef0 = setupCtx.CreateNew<BasicModel.GameMapDefinition>();
        mapDef0.Number = 0;
        mapDef0.Name = "Lorencia";
        mapDef0.IsActive = true;
        mapDef0.TerrainData = new byte[3 + (256 * 256)];
        gameConfig.Maps.Add(mapDef0);

        var mapDef2 = setupCtx.CreateNew<BasicModel.GameMapDefinition>();
        mapDef2.Number = 2;
        mapDef2.Name = "Devias";
        mapDef2.IsActive = true;
        mapDef2.TerrainData = new byte[3 + (256 * 256)];
        gameConfig.Maps.Add(mapDef2);

        var charClass = setupCtx.CreateNew<BasicModel.CharacterClass>();
        charClass.Number = 0;
        charClass.Name = "Dark Wizard";
        charClass.HomeMap = mapDef0;
        gameConfig.CharacterClasses.Add(charClass);
        await setupCtx.SaveChangesAsync().ConfigureAwait(false);

        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        await using var _ = gameContext;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.MoveAsync(new Point(100, 100)).ConfigureAwait(false);

        var map2 = (await gameContext.GetMapAsync(2).ConfigureAwait(false))!;
        var skill = new BasicModel.Skill { Number = 6, Name = "Teleport" };
        var teleportTask = player.TeleportAsync(new Point(50, 50), skill);

        await Task.Delay(100).ConfigureAwait(false);
        player.SetCurrentMapSilently(map2);
        player.Position = new Point(200, 200);

        await teleportTask.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.CurrentMap, Is.SameAs(map2));
            Assert.That(player.Position, Is.EqualTo(new Point(200, 200)));
        });
    }

    /// <summary>Points 4 and 22: Cash-shop cards, bag/vault expansions, 14:96, and 13:125 block NPC sale and drop.</summary>
    [Test]
    public void ItemRules_BlocksSellAndDrop_ForProtectedItems()
    {
        var expected = new (byte Group, short Number)[]
        {
            (13, 125),
            (14, 91),
            (14, 96),
            (14, 120),
            (14, 162),
            (14, 163),
            (14, 169),
        };

        foreach (var (group, number) in expected)
        {
            var rule = ItemRules.Rules.FirstOrDefault(r => r.Group == group && r.Number == number);
            Assert.That(rule, Is.Not.Null, $"Missing ItemRule for {group}:{number}");
            Assert.That(rule!.BlockedActions, Does.Contain(ItemRules.Blocked.Drop), $"{group}:{number} must block Drop");
            Assert.That(rule.BlockedActions, Does.Contain(ItemRules.Blocked.SellToNpc), $"{group}:{number} must block SellToNpc");
        }
    }

    /// <summary>Point 5: Class cards (14:91, 14:169) and Goblin Gold Coin (14:120) can be consumed from inventory.</summary>
    [Test]
    public async Task BagConsumeHandlers_UnlockClassesAndAddGoblinPointsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var sumClass = new BasicModel.CharacterClass { Number = 20, Name = "Summoner" };
        var rfClass = new BasicModel.CharacterClass { Number = 24, Name = "Rage Fighter" };
        gameContext.Configuration.CharacterClasses.Add(sumClass);
        gameContext.Configuration.CharacterClasses.Add(rfClass);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account!.GoblinPoints = 10;

        var sumCard = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Group = 14, Number = 91, Width = 1, Height = 1 }, Durability = 1 };
        var rfCard = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Group = 14, Number = 169, Width = 1, Height = 1 }, Durability = 1 };
        var coin = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Group = 14, Number = 120, Width = 1, Height = 1 }, Durability = 1 };
        await player.Inventory!.AddItemAsync(12, sumCard).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(13, rfCard).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(14, coin).ConfigureAwait(false);

        Assert.That(await new SummonerCardConsumeHandlerPlugIn().ConsumeItemAsync(player, sumCard, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
        Assert.That(await new RageFighterCardConsumeHandlerPlugIn().ConsumeItemAsync(player, rfCard, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
        Assert.That(await new GoblinGoldCoinConsumeHandlerPlugIn().ConsumeItemAsync(player, coin, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(player.Account.UnlockedCharacterClasses.Any(c => c.Number == 20), Is.True);
            Assert.That(player.Account.UnlockedCharacterClasses.Any(c => c.Number == 24), Is.True);
            Assert.That(player.Account.GoblinPoints, Is.EqualTo(11));
        });
    }

    /// <summary>Point 6: /auction is active by default when ItemAuctionPlugIn is active.</summary>
    [Test]
    public void AuctionCommand_DoesNotImplementDisabledByDefault()
    {
        Assert.That(typeof(IDisabledByDefault).IsAssignableFrom(typeof(AuctionChatCommandPlugIn)), Is.False);
    }

    /// <summary>Point 12: Devil's Invitation from the Arena shop has Level >= 1.</summary>
    [Test]
    public void ArenaShop_DevilsInvitation_HasNonZeroLevel()
    {
        var ticket = ArenaShopConfiguration.DefaultItems().Single(i => i.Group == 14 && i.Number == 19);
        Assert.That(ticket.Level, Is.InRange(1, 7));
    }

    /// <summary>Point 18: Mail delivery failure logs the error kind without logging address or code.</summary>
    [Test]
    public void EmailController_LogsErrorKindWithoutAddressOrCode()
    {
        var smtpKind = WebsiteAccountEmailController.FormatDeliveryErrorKind(new SmtpException(SmtpStatusCode.ServiceNotAvailable, "secret@example.com"));
        var cancelKind = WebsiteAccountEmailController.FormatDeliveryErrorKind(new OperationCanceledException("secret@example.com"));

        Assert.Multiple(() =>
        {
            Assert.That(smtpKind, Is.EqualTo("SmtpException:ServiceNotAvailable"));
            Assert.That(smtpKind, Does.Not.Contain("secret@example.com"));
            Assert.That(cancelKind, Is.EqualTo("OperationCanceledException"));
        });
    }
}
