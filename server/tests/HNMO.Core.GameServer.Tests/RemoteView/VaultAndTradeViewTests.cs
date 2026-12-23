// <copyright file="VaultAndTradeViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameLogic.Views.Vault;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the views of the vault and of trades.</summary>
[TestFixture]
internal class VaultAndTradeViewTests : ItemViewTestBase
{
    /// <summary>The vault opens with four views, one after the other.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="item">The bytes of the item.</param>
    /// <param name="pin">The number of the vault.</param>
    /// <param name="state">The expected state.</param>
    [TestCase("6.3", SmallJewel, "", 0)]
    [TestCase("106.3", ExtendedJewel, "1234", 1)]
    public async Task OpenVaultAsync(string version, string item, string pin, int state)
    {
        this.Character.Inventory!.Money = 0x0A0B0C0D;
        this.Account.Vault = new Model.ItemStorage { Id = Guid.NewGuid(), Money = 0x01020304 };
        this.Account.VaultPassword = pin;
        this.Jewel(9, this.Account.Vault);
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        Assert.That(await this.ShowAsync<IShowVaultPlugIn>(x => x.ShowVaultAsync()).ConfigureAwait(false), Is.Empty);
        var data = Hex(item);
        var packets = await this.TalkAsync(NpcWindow.VaultStorage, 240).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(4));
        Assert.That(packets[0], Is.EqualTo(Hex("C3 0B 30 02 00 00 00 00 00 00 00")));
        Assert.That(packets[1], Is.EqualTo((byte[])[0xC2, 0, (byte)(data.Length + 7), 0x31, 0, 1, 9, .. data]));
        VaultMoneyUpdateRef money = packets[2];
        Assert.That((money.Header.Code, money.Header.Length, money.Success, money.VaultMoney, money.InventoryMoney), Is.EqualTo(((byte)0x81, (byte)12, true, 0x01020304u, 0x0A0B0C0Du)));
        Assert.That(packets[3], Is.EqualTo((byte[])[0xC1, 4, 0x83, (byte)state]));
        money = await this.ShowOneAsync<IUpdateVaultMoneyPlugIn>(x => x.UpdateVaultMoneyAsync(false)).ConfigureAwait(false);
        Assert.That((money.Success, money.VaultMoney, money.InventoryMoney), Is.EqualTo((false, 0x01020304u, 0x0A0B0C0Du)));
    }

    /// <summary>After the number was entered, the vault is unlocked.</summary>
    [Test]
    public async Task UnlockedVaultAsync()
    {
        this.Account.VaultPassword = "1234";
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.VaultStorage, 240).ConfigureAwait(false);
        await new UnlockVaultAction().UnlockVaultAsync(this.Player, "1234").ConfigureAwait(false);
        Assert.That(this.Player.IsVaultLocked, Is.False);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        Assert.That(await this.ShowOneAsync<IUpdateVaultStatePlugIn>(x => x.UpdateStateAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 04 83 0C")));
    }

    /// <summary>The answers about the number of the vault.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(VaultLockChangeResult.UnlockFailedByWrongPin, 10)]
    [TestCase(VaultLockChangeResult.SetPinFailedBecauseLock, 11)]
    [TestCase(VaultLockChangeResult.Unlocked, 12)]
    [TestCase(VaultLockChangeResult.RemovePinFailedByWrongPassword, 13)]
    public async Task VaultAnswersAsync(VaultLockChangeResult result, int expected)
        => Assert.That(await this.ShowOneAsync<IShowVaultLockChangeResponse>(x => x.ShowResponseAsync(result)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 4, 0x83, (byte)expected]));

    /// <summary>Closes the vault.</summary>
    [Test]
    public async Task CloseVaultAsync() => Assert.That(await this.ShowOneAsync<ICloseVaultPlugIn>(x => x.CloseVaultAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 03 82")));

    /// <summary>The state of the button of the other one.</summary>
    /// <param name="state">The state.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(TradeButtonState.Unchecked, 0)]
    [TestCase(TradeButtonState.Checked, 1)]
    [TestCase(TradeButtonState.Red, 2)]
    public async Task ButtonAsync(TradeButtonState state, int expected)
        => Assert.That(await this.ShowOneAsync<IChangeTradeButtonStatePlugIn>(x => x.ChangeTradeButtonStateAsync(state)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 4, 0x3C, (byte)expected]));

    /// <summary>The offers of a trade.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="item">The bytes of the item.</param>
    [TestCase("6.3", SmallJewel)]
    [TestCase("106.3", ExtendedJewel)]
    public async Task OffersAsync(string version, string item)
    {
        this.Player.ClientVersion = Version(version);
        var jewel = this.Jewel(20);
        var data = Hex(item);
        Assert.That(await this.ShowOneAsync<ITradeItemAppearPlugIn>(x => x.TradeItemAppearAsync(5, jewel)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, (byte)(data.Length + 4), 0x39, 5, .. data]));
        Assert.That(await this.ShowOneAsync<ITradeItemDisappearPlugIn>(x => x.TradeItemDisappearAsync(5, jewel)).ConfigureAwait(false), Is.EqualTo(Hex("C1 04 38 05")));
        Assert.That(await this.ShowOneAsync<IRequestedTradeMoneyHasBeenSetPlugIn>(x => x.RequestedTradeMoneyHasBeenSetAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 04 3A 01")));
        Assert.That(await this.ShowOneAsync<ISetTradeMoneyPlugIn>(x => x.SetTradeMoneyAsync(0x01020304)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 3B 00 04 03 02 01")));
    }

    /// <summary>At the end the client gets the result, its items and its money, in this order.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(TradeResult.Cancelled, 0)]
    [TestCase(TradeResult.Success, 1)]
    [TestCase(TradeResult.FailedByFullInventory, 2)]
    [TestCase(TradeResult.TimedOut, 3)]
    [TestCase(TradeResult.FailedByItemsNotAllowedToTrade, 4)]
    public async Task FinishedAsync(TradeResult result, int expected)
    {
        this.Character.Inventory!.Money = 5;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var packets = await this.ShowAsync<ITradeFinishedPlugIn>(x => x.TradeFinishedAsync(result)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(new[] { [0xC1, 4, 0x3D, (byte)expected], Hex("C4 00 06 F3 10 00"), Hex("C3 08 22 FE 00 00 00 05") }));
    }

    /// <summary>A trade begins with a question and an answer.</summary>
    [Test]
    public async Task RequestAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.OtherAsync(x => x.Attributes.Add(new Model.StatAttribute(GameLogic.Tests.Bridge.ModelBuilder.Stored(Stats.Level), 300) { Id = Guid.NewGuid() })).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IShowTradeRequestPlugIn>(x => x.ShowTradeRequestAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex("C3 0D 36 53 65 6C 6C 65 72 00 00 00 00")));
        Assert.That(await this.ShowOneAsync<IShowTradeRequestAnswerPlugIn>(x => x.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 20, 0x37, .. new byte[17]]));

        other.GuildStatus = new GuildMemberStatus(0x01020304, GuildPosition.NormalMember);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(this.Player, other).ConfigureAwait(false), Is.True);
        TradeRequestAnswerRef answer = await this.ShowOneAsync<IShowTradeRequestAnswerPlugIn>(x => x.ShowTradeRequestAnswerAsync(true)).ConfigureAwait(false);
        Assert.That((answer.Accepted, answer.Name, answer.TradePartnerLevel, answer.GuildId), Is.EqualTo((true, "Seller", (ushort)300, 0x01020304u)));
        await new TradeCancelAction().CancelTradeAsync(this.Player).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
    }
}
