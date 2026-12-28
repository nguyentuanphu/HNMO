// <copyright file="ServerCoverage121To135Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Behavioral tests for server coverage audit rows 121-135 (<c>HNMO.Tests</c>).</summary>
[TestFixture]
public class ServerCoverage121To135Tests
{
    /// <summary>Row 122: <see cref="InMemoryAuctionStore.DeleteAccountRowsAsync"/> removes auctions, deliveries, and payouts for the target login only.</summary>
    [Test]
    public async Task Row122_InMemoryAuctionStore_DeleteAccountRowsAsync_RemovesTargetAccountRowsOnly()
    {
        var store = new InMemoryAuctionStore();
        var t0 = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "a1",
                SellerLogin = "alice",
                SellerCharacter = "AliceChar",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Serial = Guid.NewGuid() },
                Currency = AuctionCurrency.Zen,
                StartPrice = 100,
                CreatedAtUtc = t0,
                EndsAtUtc = t0.AddHours(1),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 5);

        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "a2",
                SellerLogin = "bob",
                SellerCharacter = "BobChar",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Serial = Guid.NewGuid() },
                Currency = AuctionCurrency.Zen,
                StartPrice = 100,
                CreatedAtUtc = t0,
                EndsAtUtc = t0.AddHours(1),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 5);

        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "a3",
                SellerLogin = "carol",
                SellerCharacter = "CarolChar",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Serial = Guid.NewGuid() },
                Currency = AuctionCurrency.Zen,
                StartPrice = 100,
                CreatedAtUtc = t0,
                EndsAtUtc = t0.AddHours(1),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 5);

        await store.PlaceBidAsync("a2", "alice", "AliceBidder", 150, minStepAbsolute: 1, minStepPercent: 0, extensionSeconds: 0, utcNow: t0.AddMinutes(5));
        await store.SettleDueAuctionsAsync(t0.AddHours(2), feePercent: 0);

        await store.DeleteAccountRowsAsync("ALICE");

        Assert.That(await store.GetAuctionAsync("a1"), Is.Null);
        Assert.That(await store.GetAuctionAsync("a2"), Is.Null);
        Assert.That(await store.GetAuctionAsync("a3"), Is.Not.Null);
        Assert.That(await store.PeekDeliveriesAsync("alice"), Is.Empty);
        Assert.That(await store.PeekDeliveriesAsync("carol"), Has.Count.EqualTo(1));
        Assert.That(await store.PeekPayoutsAsync("bob"), Has.Count.EqualTo(1));
    }

    /// <summary>Row 123: <see cref="PlayerRankingPlugIn.ForgetDeletedCharacterWhenInactive"/> removes a deleted character from the configured stats store when the plugin is inactive.</summary>
    [Test]
    public void Row123_PlayerRankingPlugIn_ForgetDeletedCharacterWhenInactive_RemovesCharacterFromConfiguredStore()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-pr-{Guid.NewGuid():N}.json");
        try
        {
            var statsStore = PlayerRankingStatsStore.Open(tempFile);
            var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
            statsStore.RecordDefeatedPlayer("DoomedHero", now);
            statsStore.RecordDefeatedPlayer("SurvivorHero", now);
            Assert.That(statsStore.GetTopDefeated(10).Select(x => x.CharacterName), Is.EquivalentTo(new[] { "DoomedHero", "SurvivorHero" }));

            var provider = new InMemoryPersistenceContextProvider();
            using var context = provider.CreateNewContext();
            var pluginConfig = context.CreateNew<PlugInConfiguration>();
            pluginConfig.TypeId = typeof(PlayerRankingPlugIn).GUID;
            pluginConfig.CustomConfiguration = JsonSerializer.Serialize(new PlayerRankingConfiguration { FileName = tempFile });

            var gameConfig = context.CreateNew<GameConfiguration>();
            gameConfig.PlugInConfigurations.Add(pluginConfig);

            var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
            var gameContext = new Mock<IGameContext>();
            gameContext.SetupGet(c => c.PlugInManager).Returns(plugInManager);
            gameContext.SetupGet(c => c.Configuration).Returns(gameConfig);

            PlayerRankingPlugIn.ForgetDeletedCharacterWhenInactive(gameContext.Object, "DoomedHero");

            var remaining = PlayerRankingStatsStore.Open(tempFile).GetTopDefeated(10).Select(x => x.CharacterName).ToList();
            Assert.That(remaining, Does.Not.Contain("DoomedHero"));
            Assert.That(remaining, Does.Contain("SurvivorHero"));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>Row 126: <see cref="LicencePickupService.RunOnceAsync"/> ignores a single transient missing state and applies on two consecutive missing states or content hash changes.</summary>
    [Test]
    public async Task Row126_LicencePickupService_RunOnceAsync_HandlesTransientMissingAndChangedLicence()
    {
        var licences = new Mock<IHostLicenseProvider>();
        var states = new Queue<LicencePickupService.LicenceFileState>(new[]
        {
            LicencePickupService.LicenceFileState.Present("h1"),
            LicencePickupService.LicenceFileState.Missing(),
            LicencePickupService.LicenceFileState.Missing(),
            LicencePickupService.LicenceFileState.Present("h2"),
        });

        var service = new LicencePickupService(
            licences.Object,
            NullLogger<LicencePickupService>.Instance,
            TimeProvider.System,
            _ => states.Dequeue(),
            () => "custom.lic",
            () => false);

        var t0 = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        await service.RunOnceAsync(t0);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Never);

        await service.RunOnceAsync(t0.AddSeconds(20));
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Never);

        await service.RunOnceAsync(t0.AddSeconds(40));
        licences.Verify(l => l.Apply("custom.lic"), Times.Once);

        await service.RunOnceAsync(t0.AddSeconds(60));
        licences.Verify(l => l.Apply("custom.lic"), Times.Exactly(2));
    }

    /// <summary>Row 128: <see cref="PentagramMixes.Mixes"/> builds the built-in category-0 mixes with expected materials, results, and pentagram numbers.</summary>
    [Test]
    public void Row128_PentagramMixes_Mixes_BuildsDefaultCategoryZeroRecipes()
    {
        var mixes = PentagramMixes.Mixes(null);
        Assert.That(mixes.Count, Is.GreaterThanOrEqualTo(4));

        var recipe1 = mixes.Single(m => m.Number == 1);
        Assert.That(recipe1.PentagramNumber, Is.EqualTo(0));
        Assert.That(recipe1.Results.Single().Number, Is.EqualTo(145));
        Assert.That(recipe1.Results.Single().Chance, Is.EqualTo(10000));

        var recipe3 = mixes.Single(m => m.Number == 3);
        Assert.That(recipe3.Results.Sum(r => r.Chance), Is.EqualTo(10000));
        Assert.That(recipe3.Results.Count, Is.EqualTo(4));

        var higher = mixes.First(m => m.Number > 3);
        Assert.That(higher.PentagramNumber, Is.EqualTo(196 + higher.Number));
    }

    /// <summary>Row 129: <see cref="TemporaryStorageReturner.PlaceOneByOneAsync"/> places largest items first, overflows storable items to vault, and returns unplaceable items to temporary storage.</summary>
    [Test]
    public async Task Row129_TemporaryStorageReturner_PlaceOneByOneAsync_PlacesBiggestFirstOverflowsToVaultAndKeepsUnplaceable()
    {
        var (player, _) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var small = context.CreateNew<Item>();
        small.ItemSlot = 1;
        small.Definition = new ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, IsStorable = true, IsBoundToCharacter = false };

        var large = context.CreateNew<Item>();
        large.ItemSlot = 0;
        large.Definition = new ItemDefinition { Group = 0, Number = 1, Width = 2, Height = 2, IsStorable = true, IsBoundToCharacter = false };

        var unplaceable = context.CreateNew<Item>();
        unplaceable.ItemSlot = 2;
        unplaceable.Definition = new ItemDefinition { Group = 13, Number = 20, Width = 1, Height = 1, IsStorable = false, IsBoundToCharacter = true };

        var tempItems = new List<Item> { small, large, unplaceable };
        var tempStorage = new Mock<IStorage>();
        tempStorage.SetupGet(s => s.Items).Returns(tempItems);
        tempStorage.Setup(s => s.RemoveItemAsync(It.IsAny<Item>())).Returns(ValueTask.CompletedTask);
        tempStorage.Setup(s => s.AddItemAsync(It.IsAny<byte>(), It.IsAny<Item>())).ReturnsAsync(true);

        var attemptOrder = new List<Item>();
        var inventory = new Mock<IInventoryStorage>();
        inventory.Setup(i => i.AddItemAsync(It.IsAny<Item>()))
            .Callback<Item>(i => attemptOrder.Add(i))
            .ReturnsAsync((Item i) => ReferenceEquals(i, small));

        var vault = new Mock<IStorage>();
        vault.Setup(v => v.AddItemAsync(It.IsAny<Item>()))
            .ReturnsAsync((Item i) => ReferenceEquals(i, large));
        player.Vault = vault.Object;

        var result = await TemporaryStorageReturner.PlaceOneByOneAsync(player, tempStorage.Object, inventory.Object);

        Assert.That(result.AllPlaced, Is.False);
        Assert.That(result.MovedToVault, Is.EqualTo(1));
        Assert.That(attemptOrder[0], Is.SameAs(large));
        tempStorage.Verify(s => s.AddItemAsync(2, unplaceable), Times.Once);
    }

    /// <summary>Row 130: <see cref="EntitlementWire.WriteQuery"/> serializes all fields including optional paths and othersInGame and round-trips through <see cref="EntitlementWire.TryReadQuery"/>.</summary>
    [Test]
    public void Row130_EntitlementWire_WriteQuery_SerializesAndRoundTripsWithOptionalFields()
    {
        var query = new EntitlementQuery
        {
            Licence = new byte[] { 1, 2, 3, 4 },
            MachineId = "machine-a",
            LegacyMachineId = "legacy-b",
            IsLegacyRetired = true,
            Season = "s9",
            Today = new DateOnly(2026, 12, 28),
            KeepsPlanOnNewComputer = true,
            IsWithdrawn = false,
            IsConfirmationOverdue = true,
            WithdrawalList = new byte[] { 9, 8 },
            Package = SecurityIntegrityStatus.Ok,
        };

        var bytesWithFolders = EntitlementWire.WriteQuery(query, listFolder: "/lists", contentRoot: "/app", othersInGame: 7);
        var json = Encoding.UTF8.GetString(bytesWithFolders);
        Assert.That(json, Does.Contain("\"listFolder\":\"/lists\""));
        Assert.That(json, Does.Contain("\"contentRoot\":\"/app\""));

        var bytes = EntitlementWire.WriteQuery(query, othersInGame: 7);
        var parsed = EntitlementWire.TryReadQuery(bytes, out var roundTripped, out var othersInGame);
        Assert.That(parsed, Is.True);
        Assert.That(othersInGame, Is.EqualTo(7));
        Assert.That(roundTripped.MachineId, Is.EqualTo("machine-a"));
        Assert.That(roundTripped.LegacyMachineId, Is.EqualTo("legacy-b"));
        Assert.That(roundTripped.IsLegacyRetired, Is.True);
        Assert.That(roundTripped.Season, Is.EqualTo("s9"));
        Assert.That(roundTripped.Today, Is.EqualTo(new DateOnly(2026, 12, 28)));
        Assert.That(roundTripped.KeepsPlanOnNewComputer, Is.True);
        Assert.That(roundTripped.IsConfirmationOverdue, Is.True);
        Assert.That(roundTripped.Package, Is.EqualTo(SecurityIntegrityStatus.Ok));
        Assert.That(roundTripped.Licence, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
        Assert.That(roundTripped.WithdrawalList, Is.EqualTo(new byte[] { 9, 8 }));
    }
}
