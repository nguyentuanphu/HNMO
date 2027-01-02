// <copyright file="OfflevelJewelVaultPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using NUnit.Framework;

/// <summary>
/// Real-PostgreSQL verification for <see cref="OfflinePlayerMuHelper.TryDepositJewelsViaVaultSessionAsync"/>:
/// (1) moving a jewel via a real vault keeper session persists bag - 1 and vault + 1 on reload (never both or neither);
/// (2) when saving fails, the state is restored cleanly and a fresh reload still has the jewel in exactly one place.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class OfflevelJewelVaultPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private static NonPlayerCharacter CreateVaultKeeper(Player player)
    {
        var def = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 240,
            Designation = "Safety Guardian",
            NpcWindow = NpcWindow.VaultStorage,
        };
        var spawn = new HNMO.Persistence.BasicModel.MonsterSpawnArea
        {
            MonsterDefinition = def,
            X1 = player.Position.X,
            X2 = player.Position.X,
            Y1 = player.Position.Y,
            Y2 = player.Position.Y,
        };
        return new NonPlayerCharacter(spawn, def, player.CurrentMap!);
    }

    private Item CreateTrackedJewel(Player player, byte group, short number)
    {
        var def = this.Configuration.Items.First(i => i.Group == group && i.Number == number);
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.Durability = 1;
        return item;
    }

    [Test]
    public async Task DepositJewel_PersistsBagMinusOneAndVaultPlusOneAsync()
    {
        var player = await this.LoadAsync("test1").ConfigureAwait(false);
        await using var gameContext = (GameContext)player.GameContext;

        var loginName = player.Account!.LoginName;
        var characterName = player.SelectedCharacter!.Name;

        var jewel = this.CreateTrackedJewel(player, group: 14, number: 13); // Jewel of Bless
        Assert.That(await player.Inventory!.AddItemAsync(12, jewel).ConfigureAwait(false), Is.True);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var bagBefore = player.Inventory.Items.Count();
        var vaultBefore = player.Account.Vault?.Items.Count ?? 0;

        var keeper = CreateVaultKeeper(player);
        var result = await OfflinePlayerMuHelper.TryDepositJewelsViaVaultSessionAsync(
            player,
            player.Inventory,
            keeper).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(OfflinePlayerMuHelper.JewelDepositOutcome.Moved));
            Assert.That(result.MovedCount, Is.EqualTo(1));
            Assert.That(result.RemainingCount, Is.EqualTo(0));
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.Vault, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        });

        using var verifyContext = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var reloadedAccount = await verifyContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
        Assert.That(reloadedAccount, Is.Not.Null);
        var reloadedChar = reloadedAccount!.Characters.First(c => c.Name == characterName);
        var bagAfter = reloadedChar.Inventory!.Items.Count;
        var vaultAfter = reloadedAccount.Vault?.Items.Count ?? 0;

        Assert.Multiple(() =>
        {
            Assert.That(bagAfter, Is.EqualTo(bagBefore - 1), "Bag should have minus one jewel after reload.");
            Assert.That(vaultAfter, Is.EqualTo(vaultBefore + 1), "Vault should have plus one jewel after reload.");
            Assert.That(bagAfter + vaultAfter, Is.EqualTo(bagBefore + vaultBefore), "Jewel must never be duplicated or lost.");
        });
    }

    [Test]
    public async Task DepositJewel_WhenSaveFails_RestoresStateAndKeepsJewelInExactlyOnePlaceAsync()
    {
        var player = await this.LoadAsync("test2").ConfigureAwait(false);
        await using var gameContext = (GameContext)player.GameContext;

        var loginName = player.Account!.LoginName;
        var characterName = player.SelectedCharacter!.Name;

        var jewel = this.CreateTrackedJewel(player, group: 14, number: 14); // Jewel of Soul
        Assert.That(await player.Inventory!.AddItemAsync(12, jewel).ConfigureAwait(false), Is.True);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var bagBefore = player.Inventory.Items.Count();
        var vaultBefore = player.Account.Vault?.Items.Count ?? 0;

        var keeper = CreateVaultKeeper(player);
        var result = await OfflinePlayerMuHelper.TryDepositJewelsViaVaultSessionAsync(
            player,
            player.Inventory,
            keeper,
            saveAsync: () => Task.FromResult(false)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(OfflinePlayerMuHelper.JewelDepositOutcome.SaveFailed));
            Assert.That(result.MovedCount, Is.EqualTo(1));
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.Vault, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        });

        using var verifyContext = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var reloadedAccount = await verifyContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
        Assert.That(reloadedAccount, Is.Not.Null);
        var reloadedChar = reloadedAccount!.Characters.First(c => c.Name == characterName);
        var bagAfter = reloadedChar.Inventory!.Items.Count;
        var vaultAfter = reloadedAccount.Vault?.Items.Count ?? 0;

        Assert.Multiple(() =>
        {
            Assert.That(bagAfter, Is.EqualTo(bagBefore), "Unsaved move must leave the jewel persisted in the bag.");
            Assert.That(vaultAfter, Is.EqualTo(vaultBefore), "Unsaved move must not appear in the vault.");
            Assert.That(bagAfter + vaultAfter, Is.EqualTo(bagBefore + vaultBefore), "Jewel must exist in exactly one place.");
        });
    }
}
