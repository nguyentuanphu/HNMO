// <copyright file="OpenWindowSaveGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemStacks;
using NUnit.Framework;

/// <summary>
/// Regression tests verifying that direct <c>SaveProgressAsync()</c> callers refuse with the standard EN/VI message
/// when a player still has an unstored item in <see cref="Player.TemporaryStorage"/> (post-mix state).
/// </summary>
[TestFixture]
public class OpenWindowSaveGuardTests
{
    private static async ValueTask<Player> CreatePlayerWithTempMixItemAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var accountMock = new Moq.Mock<HNMO.DataModel.Entities.Account>();
        accountMock.SetupAllProperties();
        accountMock.Setup(a => a.Attributes).Returns(new System.Collections.Generic.List<HNMO.AttributeSystem.StatAttribute>());
        accountMock.Setup(a => a.UnlockedCharacterClasses).Returns(new System.Collections.Generic.List<HNMO.DataModel.Configuration.CharacterClass>());
        accountMock.Object.LoginName = "testlogin";
        player.Account = accountMock.Object;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        var tempItem = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 },
            Durability = 1,
        };
        Assert.That(player.TemporaryStorage, Is.Not.Null);
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, tempItem).ConfigureAwait(false), Is.True);
        Assert.That(player.IsEveryItemStored, Is.False);
        return player;
    }

    [Test]
    public async Task ItemStackUnlock_RefusedWithStandardMessage_WhenMixItemStillInWindowAsync()
    {
        var player = await CreatePlayerWithTempMixItemAsync().ConfigureAwait(false);
        var plugIn = new ItemStackPlugIn();
        plugIn.Configuration = new ItemStackConfiguration
        {
            Enabled = true,
            Kinds = [new ItemStackKind { Key = "bless", Free = false, UnlockPrice = 100 }],
        };

        var (ok, message) = await plugIn.UnlockAsync(player, "bless").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(message, Is.EqualTo("Put the items from the other window back into your bag first."));
        });
    }

    [Test]
    public async Task MultiVaultSwitch_RefusedWithStandardMessage_WhenMixItemStillInWindowAsync()
    {
        var player = await CreatePlayerWithTempMixItemAsync().ConfigureAwait(false);
        var plugIn = new MultiVaultPlugIn();
        plugIn.Configuration = new MultiVaultConfiguration
        {
            Enabled = true,
            DefaultVaultCount = 2,
            MaxVaultsPerAccount = 5,
        };

        var vaultBefore = player.Account!.Vault;
        var (ok, message) = await plugIn.SwitchVaultAsync(player, 1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(message, Is.EqualTo("Put the items from the other window back into your bag first."));
            Assert.That(player.Account.Vault, Is.SameAs(vaultBefore), "Refusal must not create a new ItemStorage before the guard.");
        });
    }

    [Test]
    public async Task ItemStackUnlock_VietnamesePlayer_ReceivesVietnameseRefusalAsync()
    {
        var player = await CreatePlayerWithTempMixItemAsync().ConfigureAwait(false);
        player.Culture = new System.Globalization.CultureInfo("vi-VN");
        var plugIn = new ItemStackPlugIn();
        plugIn.Configuration = new ItemStackConfiguration
        {
            Enabled = true,
            Kinds = [new ItemStackKind { Key = "bless", Free = false, UnlockPrice = 100 }],
        };

        var (ok, message) = await plugIn.UnlockAsync(player, "bless").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(message, Is.EqualTo("Hãy cất vật phẩm ở cửa sổ khác vào túi đồ trước."));
        });
    }

    [Test]
    public async Task MuunOperations_RefuseWhenMixOrTradeWindowOpenAsync()
    {
        var player = await CreatePlayerWithTempMixItemAsync().ConfigureAwait(false);
        var muunPlugIn = new HNMO.GameLogic.PlugIns.SeasonNineSystems.SeasonNineSystemsPlugIn
        {
            Configuration = new HNMO.GameLogic.PlugIns.SeasonNineSystems.SeasonNineSystemsConfiguration { Enabled = true },
            IsSeasonNineRealm = () => true,
        };
        var companion = new HNMO.GameLogic.PlugIns.SeasonNineSystems.MuunCompanion(muunPlugIn);
        var sentPayloads = new System.Collections.Generic.List<string>();
        var muunView = Moq.Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.PlugIns.SeasonNineSystems.IHnmoMuunViewPlugIn>()!);
        muunView.Setup(v => v.ShowMuunAsync(Moq.It.IsAny<string>(), Moq.It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => sentPayloads.Add(json))
            .Returns(ValueTask.CompletedTask);

        var bagBefore = player.Inventory!.Items.Count();
        var zenBefore = player.Money;

        // 1. Mix window open (TemporaryStorage holds an item).
        Assert.That(player.IsEveryItemStored, Is.False);
        await companion.EvolveAsync(player).ConfigureAwait(false);
        await companion.ConvertAsync(player, 12).ConfigureAwait(false);
        await companion.LevelUpAsync(player).ConfigureAwait(false);
        await companion.FeedDuplicateAsync(player, 12).ConfigureAwait(false);
        await companion.ExchangeAsync(player, 0).ConfigureAwait(false);
        Assert.That(sentPayloads, Has.Count.EqualTo(5));
        Assert.That(sentPayloads.All(p => p.Contains("\"result\":\"WindowOpen\"")), Is.True, "All 5 Muun ops must reply WindowOpen while mix window holds items.");

        // 2. Trade window open.
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.True);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false), Is.True);
        Assert.That(player.IsEveryItemStored, Is.False);

        sentPayloads.Clear();
        await companion.EvolveAsync(player).ConfigureAwait(false);
        await companion.ConvertAsync(player, 12).ConfigureAwait(false);
        await companion.LevelUpAsync(player).ConfigureAwait(false);
        await companion.FeedDuplicateAsync(player, 12).ConfigureAwait(false);
        await companion.ExchangeAsync(player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(sentPayloads, Has.Count.EqualTo(5));
            Assert.That(sentPayloads.All(p => p.Contains("\"result\":\"WindowOpen\"")), Is.True, "All 5 Muun ops must reply WindowOpen while trade window is open.");
            Assert.That(player.Inventory.Items.Count(), Is.EqualTo(bagBefore));
            Assert.That(player.Money, Is.EqualTo(zenBefore));
        });
    }
}
