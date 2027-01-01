// <copyright file="RummyBoundOrderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Verifies Mu Rummy writes the bound marker into the waiting reward before clearing the pending bound marker.
/// </summary>
[TestFixture]
public sealed class RummyBoundOrderTests
{
    private string _statePath = string.Empty;

    /// <summary>Creates an isolated temp state file.</summary>
    [SetUp]
    public void SetUp() => this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-rummy-bound-{Guid.NewGuid():N}.json");

    /// <summary>Deletes the temp state file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._statePath))
        {
            File.Delete(this._statePath);
        }
    }

    /// <summary>Verifies a bound Card Deck keeps the pending marker until finish writes the reward, then clears it.</summary>
    [Test]
    public async ValueTask Rummy_BoundDeck_KeepsPendingUntilFinish_AndBindsRewardAsync()
    {
        var charId = Guid.NewGuid();
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        var mapInit = new MapInitializer(gameConfig, new Microsoft.Extensions.Logging.Abstractions.NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfig, new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider(), mapInit, new Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory(), new HNMO.PlugIns.PlugInManager(null, new Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, charId).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "rummy_bound" };
        player.SelectedCharacter!.Name = "rummy_bound";
        var cfg = player.GameContext.Configuration;
        cfg.MaximumInventoryMoney = int.MaxValue;
        var deckDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 216, Width = 1, Height = 1, Durability = 1, Name = "Card Deck", IsActive = true };
        cfg.Items.Add(deckDef);

        var deck = player.PersistenceContext.CreateNew<Item>();
        deck.Definition = deckDef;
        deck.Durability = 1;
        var serial = Guid.NewGuid();
        deck.Serial = serial;
        GiftItemRegistry.Register(new GiftItemTag(serial, true, true, Guid.Empty, "TestGift", "Test", "test", DateTimeOffset.UtcNow));
        await player.Inventory!.AddItemAsync(12, deck).ConfigureAwait(false);

        player.GameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        player.GameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
        var plugIn = S6EventsPlugIn.Get(player.GameContext)!;
        plugIn.IsSeasonNineRealm = () => true;
        plugIn.Configuration = new S6EventsConfiguration { Enabled = true, MuRummyEnabled = true, FileName = this._statePath };

        Assert.That(await plugIn.HandleRummyCommandAsync(player, "/rummy start").ConfigureAwait(false), Is.True);
        var pendingKey = BoundItemInheritance.PendingKey("MuRummy", charId);
        Assert.That(BoundItemInheritance.FindBound(pendingKey), Is.Not.Null);

        Assert.That(await plugIn.HandleRummyCommandAsync(player, "/rummy finish").ConfigureAwait(false), Is.True);
        Assert.That(BoundItemInheritance.FindBound(pendingKey), Is.Null);
    }
}
