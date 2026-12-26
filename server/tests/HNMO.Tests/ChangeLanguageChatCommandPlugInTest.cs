// <copyright file="ChangeLanguageChatCommandPlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.Persistence;
using Moq;

/// <summary>
/// Tests for the <see cref="ChangeLanguageChatCommandPlugIn"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ChangeLanguageChatCommandPlugInTest
{
    private ISharedAccountStore? _previousStore;

    /// <summary>Saves the active shared account store before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousStore = SharedAccountStore.Current;

    /// <summary>Restores the active shared account store after each test.</summary>
    [TearDown]
    public void TearDown() => SharedAccountStore.Current = this._previousStore;

    /// <summary>
    /// Verifies that the chosen language is stored in the account, so it is still used after the next login.
    /// </summary>
    [Test]
    public async ValueTask ChosenLanguageIsStoredInTheAccountAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LanguageIsoCode = "en";
        var plugin = new ChangeLanguageChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, "/language de").ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("de"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("de"));
    }

    /// <summary>
    /// Verifies that switching language via <c>/language vi</c> also propagates to <see cref="SharedAccountStore.Current"/>.
    /// </summary>
    [Test]
    public async ValueTask ChosenLanguageSyncsToSharedAccountStoreAsync()
    {
        var sharedStore = new Mock<ISharedAccountStore>();
        sharedStore
            .Setup(s => s.SetAccountLanguageAsync("languser", "vi", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        SharedAccountStore.Current = sharedStore.Object;

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LoginName = "languser";
        player.Account.LanguageIsoCode = "en";
        var plugin = new ChangeLanguageChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, "/language vi").ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("vi"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("vi"));
        sharedStore.Verify(s => s.SetAccountLanguageAsync("languser", "vi", It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Verifies that an unknown language changes neither the culture nor the account.
    /// </summary>
    [Test]
    public async ValueTask UnknownLanguageKeepsTheAccountAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LanguageIsoCode = "en";
        var cultureBefore = player.Culture;
        var plugin = new ChangeLanguageChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, "/language xx").ConfigureAwait(false);

        Assert.That(player.Culture, Is.EqualTo(cultureBefore));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("en"));
    }
}
