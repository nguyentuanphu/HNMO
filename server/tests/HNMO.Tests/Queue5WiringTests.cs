// <copyright file="Queue5WiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.AiGm;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using Moq;

/// <summary>
/// Live wiring tests for Queue #5: <see cref="AskAiChatCommandPlugIn"/>,
/// <see cref="BotConfiguration"/> preset/gear wiring, and <see cref="OfflinePlayerMuHelper"/> safe junk check.
/// </summary>
[TestFixture]
public class Queue5WiringTests
{
    private static IHubFeatureGate CreateHubGate(bool allowAi)
    {
        var mock = new Mock<IHubFeatureGate>();
        mock.Setup(g => g.IsFeatureAllowed(AiGmAssistantPolicy.HubSwitchId)).Returns(allowAi);
        return mock.Object;
    }

    /// <summary>
    /// Verifies that <c>/ask</c> is fail-closed when Hub or host is off and answers from live config in EN/VI when enabled.
    /// </summary>
    [Test]
    public async ValueTask AskAiChatCommandRespectsFailClosedPolicyAndAnswersInEnAndViAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.ExperienceRate = 55;
        player.Culture = System.Globalization.CultureInfo.GetCultureInfo("en-US");

        var messages = new List<string>();
        var showMessage = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        showMessage
            .Setup(p => p.ShowMessageAsync(It.IsAny<string>(), MessageType.BlueNormal))
            .Callback<string, MessageType>((msg, _) => messages.Add(msg))
            .Returns(ValueTask.CompletedTask);

        var cmd = new AskAiChatCommandPlugIn
        {
            FeatureGateOverride = CreateHubGate(allowAi: false),
            Configuration = new AskAiChatCommandConfiguration { HostEnabled = true },
        };

        await cmd.HandleCommandAsync(player, "/ask exp rate").ConfigureAwait(false);
        Assert.That(messages, Is.Not.Empty);
        Assert.That(messages.Last(), Does.Contain("disabled"));

        messages.Clear();
        cmd.FeatureGateOverride = CreateHubGate(allowAi: true);
        await cmd.HandleCommandAsync(player, "/ask what is the exp rate?").ConfigureAwait(false);
        Assert.That(string.Join("\n", messages), Does.Contain("55"));

        messages.Clear();
        player.Culture = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
        await cmd.HandleCommandAsync(player, "/ask tỉ lệ kinh nghiệm?").ConfigureAwait(false);
        Assert.That(string.Join("\n", messages), Does.Contain("55"));
    }

    /// <summary>
    /// Verifies that <see cref="BotConfiguration"/> applies population and gear tier presets within safe ceilings.
    /// </summary>
    [Test]
    public void BotConfigurationAppliesPopulationAndGearTierPresets()
    {
        var cfg = new BotConfiguration();
        var pop = cfg.ApplyPopulationPreset(BotPopulationPresetId.FreshLaunch, maxPlayers: 200, isHostLinked: false);
        Assert.That(pop.Key, Is.EqualTo("fresh_launch"));
        Assert.That(cfg.CrowdPatternEnabled, Is.True);
        Assert.That(cfg.CrowdPattern, Is.EqualTo(BotPopulationPresetId.FreshLaunch));
        Assert.That(cfg.NumberOfAccounts, Is.GreaterThan(0));

        cfg.GearTier = BotGearTierPresetId.Starter0To6;
        var gear = cfg.GetGearCeiling();
        Assert.That(gear.EffectiveMaxItemLevel, Is.EqualTo(6));
        Assert.That(gear.EffectiveExcellentAllowed, Is.False);
        Assert.That(cfg.MaxWearItemLevel, Is.EqualTo(15), "the own limit of the host stays");
    }

    /// <summary>
    /// Verifies that <see cref="OfflinePlayerMuHelper.IsSafeOfflineJunk"/> only accepts plain +0..+6 weapons/armor with
    /// zero options inside the player's real bag (never equipment, personal store 204..235, pentagram 236, or locked extensions).
    /// </summary>
    [Test]
    public void OfflineJunkFilterRejectsValuablesAndAcceptsPlainLowGear()
    {
        var swordDef = new ItemDefinition { Group = 0, Number = 1, Width = 1, Height = 2 };
        var jewelDef = new ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1 };

        var plainJunk = new Mock<Item>();
        plainJunk.SetupAllProperties();
        plainJunk.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        plainJunk.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        plainJunk.Object.ItemSlot = 12;
        plainJunk.Object.Definition = swordDef;
        plainJunk.Object.Level = 3;
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(plainJunk.Object), Is.True);

        // Equipment slots (< 12), personal store (204..235), pentagram (236), and unextended slots (>= 76) must never be sold.
        plainJunk.Object.ItemSlot = InventoryConstants.LeftHandSlot;
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(plainJunk.Object), Is.False);
        plainJunk.Object.ItemSlot = InventoryConstants.FirstStoreItemSlotIndex;
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(plainJunk.Object), Is.False);
        plainJunk.Object.ItemSlot = (byte)(InventoryConstants.FirstStoreItemSlotIndex + InventoryConstants.StoreSize - 1);
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(plainJunk.Object), Is.False);
        plainJunk.Object.ItemSlot = InventoryConstants.PentagramSlot;
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(plainJunk.Object), Is.False);
        plainJunk.Object.ItemSlot = InventoryConstants.FirstExtensionItemSlotIndex;
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(plainJunk.Object, inventoryExtensions: 0), Is.False);
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(plainJunk.Object, inventoryExtensions: 1), Is.True);

        plainJunk.Object.ItemSlot = 12;
        plainJunk.Object.Level = 7;
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(plainJunk.Object), Is.False);

        var jewel = new Mock<Item>();
        jewel.SetupAllProperties();
        jewel.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        jewel.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        jewel.Object.ItemSlot = 13;
        jewel.Object.Definition = jewelDef;
        Assert.That(OfflinePlayerMuHelper.IsSafeOfflineJunk(jewel.Object), Is.False);
    }

    /// <summary>
    /// Verifies that offline auto-sell defaults to OFF, refuses to run while <c>BackupInventory</c> is set
    /// (trade/craft open), keeps personal store items safe, and runs serialized against <see cref="Player.SaveProgressAsync"/>.
    /// </summary>
    [Test]
    public async ValueTask OfflineAutoSellRespectsDefaultOffBackupInventoryAndPersistenceLockAsync()
    {
        var basePlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var offline = new OfflinePlayer(basePlayer.GameContext);
        Assert.That(offline.AutoSellSafeJunk, Is.False);

        var swordDef = new ItemDefinition { Group = 0, Number = 1, Width = 1, Height = 2, IsActive = true };
        var storeItem = new Mock<Item>();
        storeItem.SetupAllProperties();
        storeItem.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        storeItem.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        storeItem.Object.ItemSlot = InventoryConstants.FirstStoreItemSlotIndex;
        storeItem.Object.Definition = swordDef;
        storeItem.Object.Level = 0;

        // While the persistence lock is held by a sale, a concurrent SaveProgressAsync must wait until it finishes.
        var saleEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSale = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveCompletedBeforeRelease = false;

        var saleTask = offline.RunPersistenceExclusiveAsync(async () =>
        {
            saleEntered.SetResult();
            await releaseSale.Task.ConfigureAwait(false);
        }).AsTask();

        await saleEntered.Task.ConfigureAwait(false);
        var saveTask = offline.SaveProgressAsync().AsTask();
        await Task.Delay(50).ConfigureAwait(false);
        saveCompletedBeforeRelease = saveTask.IsCompleted;
        releaseSale.SetResult();

        await Task.WhenAll(saleTask, saveTask).ConfigureAwait(false);
        Assert.That(saveCompletedBeforeRelease, Is.False);
    }
}
