// <copyright file="Queue5WiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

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
        Assert.That(cfg.PresenceRotation, Is.True);
        Assert.That(cfg.NumberOfAccounts, Is.GreaterThan(0));

        var gear = cfg.ApplyGearTierPreset(BotGearTierPresetId.Starter0To6);
        Assert.That(gear.EffectiveMaxItemLevel, Is.EqualTo(6));
        Assert.That(cfg.MaxWearItemLevel, Is.EqualTo(6));
        Assert.That(cfg.AllowExcellentGear, Is.False);
    }

    /// <summary>
    /// Verifies that <see cref="OfflinePlayerMuHelper.IsSafeOfflineJunk"/> only accepts plain +0..+6 weapons/armor with zero options.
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
}
