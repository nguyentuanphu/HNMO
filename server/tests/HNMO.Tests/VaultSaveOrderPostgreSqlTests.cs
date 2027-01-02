// <copyright file="VaultSaveOrderPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameServer.MessageHandler.Vault;
using HNMO.Network.Packets.ClientToServer;
using Moq;
using NUnit.Framework;

/// <summary>
/// Real-PostgreSQL verification for vault save order (no Chaos Machine changes):
/// (1) locked vault withdraw returns <c>false</c> (never hardcoded <c>true</c>), and deposit persists on reload;
/// (2) vault PIN set and remove persist immediately before reply;
/// (3) vault PIN changes are refused while a trade or mix window (<see cref="Player.BackupInventory"/>) is open.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class VaultSaveOrderPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private static byte[] BuildVaultMoneyPacket(VaultMoveMoneyRequest.VaultMoneyMoveDirection direction, uint amount)
    {
        var packet = new byte[VaultMoveMoneyRequest.Length];
        packet[0] = 0xC1;
        packet[1] = (byte)VaultMoveMoneyRequest.Length;
        packet[2] = VaultMoveMoneyRequest.Code;
        packet[3] = (byte)direction;
        BitConverter.GetBytes(amount).CopyTo(packet, 4);
        return packet;
    }

    private static void OpenVaultInMemory(Player player)
    {
        player.Account!.Vault ??= player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        player.Vault = new Storage(InventoryConstants.WarehouseSize, player.Account.Vault, throwOnOverflow: false);
    }

    [Test]
    public async Task VaultMoney_LockedWithdrawReportsFalse_AndDepositPersistsOnReloadAsync()
    {
        var player = await this.LoadAsync("test1").ConfigureAwait(false);
        await using var gameContext = (GameContext)player.GameContext;

        var loginName = player.Account!.LoginName;
        var characterName = player.SelectedCharacter!.Name;
        OpenVaultInMemory(player);

        var updates = new List<bool>();
        var viewMock = new Mock<IUpdateVaultMoneyPlugIn>();
        viewMock.Setup(v => v.UpdateVaultMoneyAsync(It.IsAny<bool>()))
            .Callback<bool>(ok => updates.Add(ok))
            .Returns(ValueTask.CompletedTask);
        ((MockViewPlugInContainer)player.ViewPlugIns).RegisterPlugIn<IUpdateVaultMoneyPlugIn>(viewMock.Object);

        var handler = new VaultMoneyHandlerPlugIn();

        var bagBefore = player.Money;
        var vaultBefore = player.Account.Vault!.Money;
        await handler.HandlePacketAsync(player, BuildVaultMoneyPacket(VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault, 500)).ConfigureAwait(false);
        Assert.That(updates.Last(), Is.True);

        player.IsVaultLocked = true;
        await handler.HandlePacketAsync(player, BuildVaultMoneyPacket(VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory, 200)).ConfigureAwait(false);
        Assert.That(updates.Last(), Is.False);

        using var verifyContext = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var reloaded = await verifyContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
        Assert.That(reloaded, Is.Not.Null);
        var reloadedChar = reloaded!.Characters.First(c => c.Name == characterName);

        Assert.Multiple(() =>
        {
            Assert.That(reloadedChar.Inventory!.Money, Is.EqualTo(bagBefore - 500));
            Assert.That(reloaded.Vault!.Money, Is.EqualTo(vaultBefore + 500));
        });
    }

    [Test]
    public async Task VaultPin_SetAndRemove_PersistImmediatelyBeforeReplyAsync()
    {
        var player = await this.LoadAsync("test2").ConfigureAwait(false);
        await using var gameContext = (GameContext)player.GameContext;

        var loginName = player.Account!.LoginName;
        var plainPassword = "secret-password";
        player.Account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(plainPassword);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var setAction = new SetVaultPinAction();
        await setAction.SetPinAsync(player, "4321", plainPassword).ConfigureAwait(false);

        using (var verifyAfterSet = this.ContextProvider.CreateNewPlayerContext(this.Configuration))
        {
            var afterSet = await verifyAfterSet.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            Assert.That(string.IsNullOrWhiteSpace(afterSet!.VaultPassword), Is.False, "PIN must be persisted right after SetPinAsync.");
        }

        var removeAction = new RemoveVaultPinAction();
        await removeAction.RemovePinAsync(player, plainPassword).ConfigureAwait(false);

        using (var verifyAfterRemove = this.ContextProvider.CreateNewPlayerContext(this.Configuration))
        {
            var afterRemove = await verifyAfterRemove.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            Assert.That(string.IsNullOrEmpty(afterRemove!.VaultPassword), Is.True, "PIN removal must be persisted right after RemovePinAsync.");
        }
    }

    [Test]
    public async Task VaultPin_RefusedWhileTradeOrMixWindowOpenAsync()
    {
        var player = await this.LoadAsync("test3").ConfigureAwait(false);
        await using var gameContext = (GameContext)player.GameContext;

        var plainPassword = "secret-password";
        player.Account!.PasswordHash = BCrypt.Net.BCrypt.HashPassword(plainPassword);
        player.Account.VaultPassword = string.Empty;
        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);

        var setResults = new List<VaultLockChangeResult>();
        var viewMock = new Mock<IShowVaultLockChangeResponse>();
        viewMock.Setup(v => v.ShowResponseAsync(It.IsAny<VaultLockChangeResult>()))
            .Callback<VaultLockChangeResult>(r => setResults.Add(r))
            .Returns(ValueTask.CompletedTask);
        ((MockViewPlugInContainer)player.ViewPlugIns).RegisterPlugIn<IShowVaultLockChangeResponse>(viewMock.Object);

        await new SetVaultPinAction().SetPinAsync(player, "4321", plainPassword).ConfigureAwait(false);
        Assert.That(setResults.Last(), Is.EqualTo(VaultLockChangeResult.SetPinFailedBecauseLock));
        Assert.That(player.Account.VaultPassword, Is.Empty);

        player.BackupInventory = null;
    }
}
