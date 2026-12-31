// <copyright file="Batch54FollowUp2BHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic tests verifying Market and Jewel Bank command handlers execute inside <see cref="Player.RunPersistenceExclusiveAsync"/>.</summary>
[TestFixture]
internal sealed class Batch54FollowUp2BHandlerTests : ViewTestBase
{
    /// <summary>Item 15: Market and Jewel Bank handlers wait until the player's active save turn completes before mutating state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item15_MarketAndJewelBankHandlersWaitForPlayerSaveTurnAsync()
    {
        var store = new InMemoryStateStore();
        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 10, Name = "Jewel of Bless", IsActive = true };
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration { FileName = "h-mk.json", SafeZoneOnly = false, AccessFee = 50, AccessFeeCoinType = CashShopCoinType.WCoinC, ListingZenFee = 0 },
            StateStore = store,
            SavePlayer = _ => true,
        };
        var bank = new JewelBankPlugIn
        {
            Configuration = new JewelBankConfiguration { FileName = "h-jb.json", SafeZoneOnly = false, DepositZenFee = 0, Jewels = [new() { Key = "bless", Group = 14, Number = 13, Enabled = true }] },
            StateStore = store,
            SavePlayer = _ => true,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(bank);
        this.World.Configuration.Items.Add(blessDef);

        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "turn54";
        this.Player.Account.WCoinC = 100;

        var jewel = this.Player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = blessDef;
        jewel.Durability = 1;
        jewel.ItemSlot = 12;
        Assert.That(await this.Player.Inventory!.AddItemAsync(jewel).ConfigureAwait(false), Is.True);

        var marketHandler = new HnmoMarketCommandHandlerPlugIn();
        var bankHandler = new HnmoJewelBankCommandHandlerPlugIn();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var turnTask = this.Player.RunPersistenceExclusiveAsync(async () =>
        {
            entered.SetResult();
            await gate.Task.ConfigureAwait(false);
        }).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var marketPacket = BuildMarketPacket(HnmoMarketCommand.HnmoMarketActionType.PayAccess);
        var bankPacket = BuildBankPacket(2, "bless", 1);

        var marketTask = marketHandler.HandlePacketAsync(this.Player, marketPacket).AsTask();
        var bankTask = bankHandler.HandlePacketAsync(this.Player, bankPacket).AsTask();

        await Task.Delay(50).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(marketTask.IsCompleted, Is.False, "Market handler must wait for the player's save turn.");
            Assert.That(bankTask.IsCompleted, Is.False, "JewelBank handler must wait for the player's save turn.");
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(100), "Coins must not change while save turn is held.");
            Assert.That(bank.GetBalance("turn54", "bless"), Is.Zero, "Bank balance must not change while save turn is held.");
        });

        gate.SetResult();
        await Task.WhenAll(turnTask, marketTask, bankTask).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(50));
            Assert.That(bank.GetBalance("turn54", "bless"), Is.EqualTo(1));
        });
    }

    private static Memory<byte> BuildMarketPacket(HnmoMarketCommand.HnmoMarketActionType action)
    {
        var buffer = new byte[59];
        buffer[0] = 0xC1;
        buffer[1] = 59;
        buffer[2] = 0xF5;
        buffer[3] = 0x38;
        buffer[4] = (byte)action;
        return buffer;
    }

    private static Memory<byte> BuildBankPacket(byte action, string key, uint amount)
    {
        var buffer = new byte[64];
        buffer[0] = 0xC1;
        buffer[1] = (byte)buffer.Length;
        buffer[2] = 0xF5;
        buffer[3] = 0x3A;
        buffer[4] = action;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(6, 4), amount);
        var keyBytes = System.Text.Encoding.UTF8.GetBytes(key);
        keyBytes.CopyTo(buffer.AsSpan(10));
        return buffer;
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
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
