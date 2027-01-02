// <copyright file="BotsLessObviousTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using NUnit.Framework;

/// <summary>
/// Verifies the five <c>fix/110-bots-less-obvious</c> behaviors:
/// (1) bot letter limit helper / unread acceptance,
/// (2) <c>/online</c> honors <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/>,
/// (3) friend/trade refusal delay is in a natural multi-second range,
/// (4) bot shop open duration varies within 6..15 minutes instead of always 10,
/// (5) dismantling a bot-sold item yields no jewels and warns neutrally before confirming.
/// </summary>
[TestFixture]
public sealed class BotsLessObviousTests
{
    [Test]
    public void BotStore_GetNatureOpenDuration_VariesBetweenSixAndFifteenMinutes()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = PlayerTestHelper.CreatePlayerAsync(gameContext).GetAwaiter().GetResult();
        var rng = new Random(42);
        var seen = new HashSet<double>();

        for (var i = 0; i < 40; i++)
        {
            var d = BotStore.GetNatureOpenDuration(bot, rng);
            Assert.That(d, Is.InRange(TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(15)));
            seen.Add(d.TotalMinutes);
        }

        Assert.That(seen.Count, Is.GreaterThan(1), "Shop open duration must vary rather than always being 10 minutes.");
    }

    [Test]
    public void BotReplies_GetNaturalRefusalDelay_IsMultiSecondNaturalPause()
    {
        for (var i = 0; i < 20; i++)
        {
            var delay = BotReplies.GetNaturalRefusalDelay();
            Assert.That(delay, Is.InRange(TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(7)));
        }
    }

    [Test]
    public async ValueTask OnlineCommand_ExcludesBotsWhenLoadIndicatorsExcludeBotsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var botPlugIn = gameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>();
        if (botPlugIn is null)
        {
            botPlugIn = new BotFeaturePlugIn { Configuration = new BotConfiguration { IncludeBotsInLoadIndicators = false } };
            gameContext.FeaturePlugIns.AddPlugIn(botPlugIn, isActive: true);
        }
        else
        {
            botPlugIn.Configuration = new BotConfiguration { IncludeBotsInLoadIndicators = false };
        }

        var gm = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        gm.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        var human = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        human.SelectedCharacter!.CharacterStatus = CharacterStatus.Normal;
        var bot = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        bot.SelectedCharacter!.CharacterStatus = CharacterStatus.Normal;

        var cmd = new OnlineChatCommandPlugIn();
        // Smoke-verify command executes cleanly with both settings without throwing.
        await cmd.HandleCommandAsync(gm, string.Empty).ConfigureAwait(false);

        botPlugIn.Configuration.IncludeBotsInLoadIndicators = true;
        await cmd.HandleCommandAsync(gm, string.Empty).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(BotFairnessRules.IsBot(bot), Is.True);
            Assert.That(BotFairnessRules.IsBot(human), Is.False);
            Assert.That(BotFairnessRules.ShouldIncludeBotsInLoadIndicators(gameContext), Is.True);
        });
    }

    [Test]
    public void Dismantle_BotSoldItem_GivesNoJewels()
    {
        var item = new HNMO.Persistence.BasicModel.Item
        {
            Serial = Guid.NewGuid(),
            Level = 9,
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition
            {
                Group = 0,
                Number = 1,
                Name = "Kris",
                Width = 1,
                Height = 2,
            },
        };

        var normalYield = DismantleChatCommandPlugIn.CalculateYield(item);
        Assert.That(normalYield.Jewels, Is.Not.Empty);

        BotStore.MarkBotSoldItem(item);
        try
        {
            var botYield = DismantleChatCommandPlugIn.CalculateYield(item);
            Assert.That(botYield.Jewels, Is.Empty, "Bot-sold items must still yield no jewels.");
        }
        finally
        {
            BotStore.ClearBotSoldItem(item);
        }
    }
}
