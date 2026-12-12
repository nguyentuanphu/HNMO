// <copyright file="OnboardingPlugInLoginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Onboarding;

/// <summary>
/// The starter kit through the plug-in's login path (<see cref="OnboardingPlugIn.PlayerStateChangedAsync"/>), not only
/// through the engine: a new character which enters the world gets the kit, once, also when it enters again.
/// </summary>
[TestFixture]
public class OnboardingPlugInLoginTests
{
    /// <summary>
    /// A new character which enters the world from the character selection gets the kit's zen; a second login gives no
    /// second kit. The negative control: a character which isn't new gets nothing.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ANewCharacterGetsTheKitOnceAtItsLoginAsync()
    {
        var plugIn = new OnboardingPlugIn { Configuration = ZenOnlyKit() };
        var player = await CreatePlayerAsync("kit" + Guid.NewGuid().ToString("N")[..8], createdUtc: DateTime.UtcNow, level: 1).ConfigureAwait(false);
        var before = player.Money;

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await WaitForAsync(() => player.Money == before + 1234).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(before + 1234), "the kit's zen arrived");
        var characterId = player.SelectedCharacter!.Id.ToString();
        Assert.That(plugIn.GetEngine().Owed(characterId), Is.Empty, "and nothing waits");

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await Task.Delay(500).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(before + 1234), "no second kit at the next login");

        var old = await CreatePlayerAsync("old" + Guid.NewGuid().ToString("N")[..8], createdUtc: DateTime.UtcNow.AddYears(-1), level: 200).ConfigureAwait(false);
        var oldMoney = old.Money;
        await plugIn.PlayerStateChangedAsync(old, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await Task.Delay(500).ConfigureAwait(false);
        Assert.That(old.Money, Is.EqualTo(oldMoney), "a character which isn't new gets nothing");
    }

    private static OnboardingConfiguration ZenOnlyKit()
    {
        var configuration = new OnboardingConfiguration { FileName = string.Empty };
        var kit = configuration.StarterKit;
        kit.Enabled = true;
        kit.ItemsEnabled = false;
        kit.ZenEnabled = true;
        kit.Zen = 1234;
        kit.CoinsEnabled = false;
        kit.PointsEnabled = false;
        kit.ExperienceBuff.Enabled = false;
        return configuration;
    }

    private static async Task<Player> CreatePlayerAsync(string login, DateTime createdUtc, int level)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.Account!.LoginName = login;
        var character = player.SelectedCharacter!;
        character.Id = Guid.NewGuid();
        character.Name = login;
        character.CreateDate = createdUtc;
        player.Attributes![HNMO.GameLogic.Attributes.Stats.Level] = level;
        return player;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }
    }
}
