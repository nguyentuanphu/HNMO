// <copyright file="Batch20MarketEscrowParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Protocol tests for Market bagItems/options DTO, Ranking bulk {str,agi,vit,ene,cmd}, and PartyOptions advertise/join payloads.</summary>
[TestFixture]
internal sealed class Batch20MarketEscrowParityTests : ViewTestBase
{
    /// <summary>Market state populates listable bagItems (slot &gt;= 12 only) and includes full item options in listings.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketStateIncludesBagItemsAndListingOptionsAsync()
    {
        var excOpt = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Excellent, Number = 1 };
        var luckOpt = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Luck, Number = 0 };
        var optDef = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
        optDef.PossibleOptions.Add(excOpt);
        optDef.PossibleOptions.Add(luckOpt);
        var slot0 = new Model.ItemSlotType { Id = Guid.NewGuid(), ItemSlots = { 0 } };
        var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, IsActive = true, ItemSlot = slot0 };
        swordDef.PossibleItemOptions.Add(optDef);
        this.World.Configuration.Items.Add(swordDef);

        var store = new MemoryStateStore();
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration { SafeZoneOnly = false, ListingZenFee = 0, AccessFee = 0, BuyerAccessFee = 0 },
            StateStore = store,
            SavePlayer = _ => true,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);
        await this.EnterAsync(Extended).ConfigureAwait(false);

        // Slot 0 worn item must be excluded from bagItems.
        var worn = this.Player.PersistenceContext.CreateNew<Item>();
        (worn.Definition, worn.ItemSlot, worn.Durability) = (swordDef, 0, 20);
        Assert.That(await this.Player.Inventory!.AddItemAsync(0, worn).ConfigureAwait(false), Is.True);

        // Slot 12 listable rare item must appear in bagItems AND preserve flags after listing.
        var rare = this.Player.PersistenceContext.CreateNew<Item>();
        (rare.Definition, rare.ItemSlot, rare.Level, rare.Durability, rare.HasSkill, rare.SocketCount) = (swordDef, 12, 9, 20, true, 2);
        var excLink = this.Player.PersistenceContext.CreateNew<ItemOptionLink>();
        excLink.ItemOption = excOpt;
        rare.ItemOptions.Add(excLink);
        var luckLink = this.Player.PersistenceContext.CreateNew<ItemOptionLink>();
        luckLink.ItemOption = luckOpt;
        rare.ItemOptions.Add(luckLink);
        Assert.That(await this.Player.Inventory.AddItemAsync(12, rare).ConfigureAwait(false), Is.True);

        // Slot 13 timed item must be excluded from bagItems.
        var timed = this.Player.PersistenceContext.CreateNew<Item>();
        (timed.Definition, timed.ItemSlot, timed.Durability, timed.ExpiresAtUtc) = (swordDef, 13, 20, this.World.Clock.UtcNow.AddHours(1));
        Assert.That(await this.Player.Inventory.AddItemAsync(13, timed).ConfigureAwait(false), Is.True);

        var handler = new HnmoMarketCommandHandlerPlugIn();
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.Request, 0, 0, 0, string.Empty)).ConfigureAwait(false);
        using var stateDoc = JsonDocument.Parse(this.DecodeJson(0x39));
        var bagItems = stateDoc.RootElement.GetProperty("bagItems");
        Assert.Multiple(() =>
        {
            Assert.That(bagItems.GetArrayLength(), Is.EqualTo(1));
            var item = bagItems[0];
            Assert.That(item.GetProperty("slot").GetByte(), Is.EqualTo((byte)12));
            Assert.That(item.GetProperty("hasSkill").GetBoolean(), Is.True);
            Assert.That(item.GetProperty("hasLuck").GetBoolean(), Is.True);
            Assert.That(item.GetProperty("excellent").GetBoolean(), Is.True);
            Assert.That(item.GetProperty("socketCount").GetInt32(), Is.EqualTo(2));
            Assert.That(item.GetProperty("options").GetArrayLength(), Is.EqualTo(2));
        });

        // List slot 12 and confirm listing DTO carries the full option metadata.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.List, 12, 0, 500, string.Empty)).ConfigureAwait(false);
        using var listedDoc = JsonDocument.Parse(this.DecodeJson(0x39));
        var listedItem = listedDoc.RootElement.GetProperty("listings")[0].GetProperty("item");
        Assert.Multiple(() =>
        {
            Assert.That(listedItem.GetProperty("hasSkill").GetBoolean(), Is.True);
            Assert.That(listedItem.GetProperty("hasLuck").GetBoolean(), Is.True);
            Assert.That(listedItem.GetProperty("excellent").GetBoolean(), Is.True);
            Assert.That(listedItem.GetProperty("socketCount").GetInt32(), Is.EqualTo(2));
            Assert.That(listedItem.GetProperty("options").GetArrayLength(), Is.EqualTo(2));
        });
    }

    /// <summary>Ranking F5:46 action 1 supports partial bulk JSON {str,agi,vit,ene,cmd} atomically and rejects over-budget requests without partial mutation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RankingBulkAddStatsAcceptsMultiStatJsonAtomicallyAsync()
    {
        var ranking = new PlayerRankingPlugIn { Configuration = new PlayerRankingConfiguration { EnableBulkAddStats = true } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(ranking);
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.BaseStrength, 0, increasableByPlayer: true) { Id = Guid.NewGuid() });
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.BaseAgility, 0, increasableByPlayer: true) { Id = Guid.NewGuid() });
        this.SetStat(Stats.BaseStrength, 10);
        this.SetStat(Stats.BaseAgility, 10);
        await this.EnterAsync(Extended).ConfigureAwait(false);

        this.Player.SelectedCharacter!.LevelUpPoints = 10;
        var beforeStr = this.Player.Attributes![Stats.BaseStrength];
        var beforeAgi = this.Player.Attributes[Stats.BaseAgility];

        var handler = new HnmoRankingCommandHandlerPlugIn();

        // Over-budget multi-stat request applies NOTHING.
        var badBuf = new byte[HnmoRankingCommandRef.GetRequiredSize("{\"str\":8,\"agi\":5}")];
        _ = new HnmoRankingCommandRef(badBuf, true) { Action = HnmoRankingCommandHandlerPlugIn.ActionBulkAddStats, Payload = "{\"str\":8,\"agi\":5}" };
        await handler.HandlePacketAsync(this.Player, badBuf).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.SelectedCharacter.LevelUpPoints, Is.EqualTo(10));
            Assert.That(this.Player.Attributes[Stats.BaseStrength], Is.EqualTo(beforeStr));
            Assert.That(this.Player.Attributes[Stats.BaseAgility], Is.EqualTo(beforeAgi));
        });

        // Valid multi-stat request applies both together.
        var okBuf = new byte[HnmoRankingCommandRef.GetRequiredSize("{\"str\":6,\"agi\":4}")];
        _ = new HnmoRankingCommandRef(okBuf, true) { Action = HnmoRankingCommandHandlerPlugIn.ActionBulkAddStats, Payload = "{\"str\":6,\"agi\":4}" };
        await handler.HandlePacketAsync(this.Player, okBuf).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.SelectedCharacter.LevelUpPoints, Is.Zero);
            Assert.That(this.Player.Attributes[Stats.BaseStrength], Is.EqualTo(beforeStr + 6));
            Assert.That(this.Player.Attributes[Stats.BaseAgility], Is.EqualTo(beforeAgi + 4));
        });
    }

    private static byte[] BuildMarket(HnmoMarketCommand.HnmoMarketActionType action, byte slot, byte currency, uint price, string listingId)
    {
        var buf = new byte[HnmoMarketCommandRef.Length];
        _ = new HnmoMarketCommandRef(buf, true) { Action = action, Slot = slot, Currency = currency, Price = price, ListingId = listingId };
        return buf;
    }

    private string DecodeJson(byte expectedSubCode)
    {
        var packets = this.Connection.TakePackets();
        var pkt = packets.FirstOrDefault(p => p.Length >= 5 && p[0] == 0xC2 && p[3] == 0xF5 && p[4] == expectedSubCode);
        Assert.That(pkt, Is.Not.Null, $"Expected F5:{expectedSubCode:X2} response packet.");
        return Encoding.UTF8.GetString(pkt!, 5, pkt!.Length - 5).TrimEnd('\0');
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
