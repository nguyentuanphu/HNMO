// <copyright file="Batch18F5CodesAndVaultTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.IO;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies aligned web-client action-code tables for Jewel Bank, Escrow, Item Stacks, and Custom Ranks.</summary>
[TestFixture]
internal sealed class Batch18F5CodesAndVaultTests : ViewTestBase
{
    private InMemoryStateStore _store = null!;
    private string _tempDir = null!;

    [SetUp]
    public void SetUpStore()
    {
        this._store = new InMemoryStateStore();
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-b18-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDownStore()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Jewel Bank uses 0=state, 2=deposit, 3=depositAll, 4=withdraw, 5=clearMaster, and rejects 1 as unsupported.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelBankActionCodesMatchClientTableAsync()
    {
        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 10, IsActive = true };
        this.World.Configuration.Items.Add(blessDef);
        var bank = new JewelBankPlugIn
        {
            Configuration = new JewelBankConfiguration { SafeZoneOnly = false, DepositZenFee = 0, WithdrawZenFee = 0 },
            StateStore = this._store,
            SavePlayer = _ => true,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(bank);
        await this.EnterAsync(Extended).ConfigureAwait(false);

        var handler = new HnmoJewelBankCommandHandlerPlugIn();

        // 0 = state.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildJewelBank(0, 0, 0, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x3B), Does.Not.Contain("unsupportedAction"));

        // 1 = unsupported (no longer aliased to state).
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildJewelBank(1, 0, 0, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x3B), Does.Contain("unsupportedAction"));

        // 3 = deposit all.
        var j1 = this.Player.PersistenceContext.CreateNew<Item>();
        (j1.Definition, j1.Durability, j1.ItemSlot) = (blessDef, 1, 12);
        var j2 = this.Player.PersistenceContext.CreateNew<Item>();
        (j2.Definition, j2.Durability, j2.ItemSlot) = (blessDef, 1, 13);
        Assert.That(await this.Player.Inventory!.AddItemAsync(j1).ConfigureAwait(false), Is.True);
        Assert.That(await this.Player.Inventory.AddItemAsync(j2).ConfigureAwait(false), Is.True);

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildJewelBank(3, 0, 0, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x3B), Does.Contain("\"deposited\":2"));
        Assert.That(bank.GetBalance(this.Player.Account!.LoginName, "bless"), Is.EqualTo(2));

        // 4 = withdraw.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildJewelBank(4, 0, 1, "bless")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x3B), Does.Contain("\"ok\":true"));
        Assert.That(bank.GetBalance(this.Player.Account.LoginName, "bless"), Is.EqualTo(1));

        // 5 = clear master (responds cleanly without crashing even with 0 spent points).
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildJewelBank(5, 0, 0, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x3B), Is.Not.Empty);
    }

    /// <summary>Escrow enforces 0=state, 1=create, 2=buy (buyer only), 3=cancel (pending only), 4=claim (never unpaid!), and rejects unknown actions.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EscrowActionCodesAndUnpaidReleaseGuardAsync()
    {
        var escrow = new EscrowContractsPlugIn { Configuration = new EscrowConfiguration { Enabled = true }, StateStore = this._store };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(escrow);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "seller1";
        var login = this.Player.Account.LoginName;
        var handler = new HnmoEscrowCommandHandlerPlugIn();

        // 1 = create contract as seller.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(1, "{\"buyerLogin\":\"otherbuyer\",\"currency\":\"Zen\",\"price\":500}")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("\"isError\":false"));
        var created = this._store.Read<EscrowContractsPlugIn.EscrowState>(escrow.Configuration.FileName, EscrowContractsPlugIn.SectionKey)!.OpenContracts.Single();

        // 4 = claim on unpaid Pending contract must be REFUSED.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(4, created.Id)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("Unpaid contracts cannot be released"));

        // 3 = cancel pending contract succeeds.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(3, created.Id)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("Contract cancelled"));

        // Seed contract where Player is buyer -> 4=claim unpaid STILL refused; 2=buy succeeds; 4=claim after Paid succeeds.
        this._store.Update<EscrowContractsPlugIn.EscrowState>(escrow.Configuration.FileName, EscrowContractsPlugIn.SectionKey, cur =>
        {
            var next = cur ?? new EscrowContractsPlugIn.EscrowState();
            next.OpenContracts.Add(new EscrowContractsPlugIn.EscrowContract
            {
                Id = "buyme",
                SellerLogin = "seller99",
                BuyerLogin = login,
                Price = 200,
                CreatedUtc = this.World.Clock.UtcNow,
                DeadlineUtc = this.World.Clock.UtcNow.AddHours(1),
            });
            return next;
        });

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(4, "buyme")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("Unpaid contracts cannot be released"));

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(2, "buyme")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("marked as paid"));

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(4, "buyme")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("released"));

        // Unknown action code 12 returns clean error.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(12, "buyme")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("Unsupported escrow action"));
    }

    /// <summary>Item Stacks uses 0=state, 1=split, 2=unlock (rejects 3); Custom Ranks uses 0=state, 1=select (rejects 2).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemStacksAndCustomRanksActionCodesMatchClientTableAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "hnmo-state.json");
        var stacks = new ItemStacksPlugIn
        {
            Configuration = new ItemStacksConfiguration
            {
                FileName = stateFile,
                Enabled = true,
                UnlockCoinType = CashShopCoinType.WCoinC,
                Kinds = [new ItemStackKind { Key = "j", NameEn = "J", NameVi = "J", Free = false, Limit = 50, UnlockPrice = 10, Items = ["14:13"] }],
            },
        };
        var ranks = new CustomRanksPlugIn
        {
            Configuration = new CustomRanksConfiguration
            {
                FileName = stateFile,
                Enabled = true,
                Tiers = [new CustomRankTierConfiguration { Id = "r1", Enabled = true, TitleEn = "R1", TitleVi = "R1", MinLevel = 1 }],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(stacks);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(ranks);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.WCoinC = 100;

        var stackHandler = new HnmoItemStackCommandHandlerPlugIn();
        _ = this.Connection.TakePackets();
        await stackHandler.HandlePacketAsync(this.Player, BuildItemStack(2, 0, 0, 0, "j")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x51), Does.Contain("\"success\":true"));

        _ = this.Connection.TakePackets();
        await stackHandler.HandlePacketAsync(this.Player, BuildItemStack(3, 0, 0, 0, "j")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x51), Does.Contain("Unsupported"));

        var rankHandler = new HnmoCustomRanksCommandHandlerPlugIn();
        _ = this.Connection.TakePackets();
        await rankHandler.HandlePacketAsync(this.Player, BuildCustomRanks(1, "r1")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x49), Does.Contain("\"selectedRankId\":\"r1\""));

        _ = this.Connection.TakePackets();
        await rankHandler.HandlePacketAsync(this.Player, BuildCustomRanks(2, "other")).ConfigureAwait(false);
        var rankJson = this.DecodeJson(0x49);
        Assert.That(rankJson, Does.Contain("\"selectedRankId\":\"r1\""));
    }

    private static byte[] BuildJewelBank(byte action, byte slot, uint amount, string key)
    {
        var buf = new byte[HnmoJewelBankCommandRef.GetRequiredSize(key)];
        _ = new HnmoJewelBankCommandRef(buf, true) { Action = action, Slot = slot, Amount = amount, Key = key };
        return buf;
    }

    private static byte[] BuildEscrow(byte action, string payload)
    {
        var buf = new byte[HnmoEscrowCommandRef.GetRequiredSize(payload)];
        _ = new HnmoEscrowCommandRef(buf, true) { Action = action, Payload = payload };
        return buf;
    }

    private static byte[] BuildItemStack(byte action, byte storage, byte slot, byte count, string kind)
    {
        var buf = new byte[HnmoItemStackCommandRef.GetRequiredSize(kind)];
        _ = new HnmoItemStackCommandRef(buf, true) { Action = action, Storage = storage, Slot = slot, Count = count, Kind = kind };
        return buf;
    }

    private static byte[] BuildCustomRanks(byte action, string rankId)
    {
        var buf = new byte[HnmoCustomRanksCommandRef.GetRequiredSize(rankId)];
        _ = new HnmoCustomRanksCommandRef(buf, true) { Action = action, RankId = rankId };
        return buf;
    }

    private string DecodeJson(byte expectedSubCode)
    {
        var packets = this.Connection.TakePackets();
        var pkt = packets.FirstOrDefault(p => p.Length >= 5 && p[0] == 0xC2 && p[3] == 0xF5 && p[4] == expectedSubCode);
        Assert.That(pkt, Is.Not.Null, $"Expected F5:{expectedSubCode:X2} response packet.");
        return Encoding.UTF8.GetString(pkt!, 5, pkt!.Length - 5).TrimEnd('\0');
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
