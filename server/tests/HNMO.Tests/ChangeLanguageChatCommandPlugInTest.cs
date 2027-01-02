// <copyright file="ChangeLanguageChatCommandPlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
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
        player.Account!.LanguageIsoCode = "vi";
        var plugin = new ChangeLanguageChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, "/language en").ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("en"));
    }

    /// <summary>
    /// Verifies that removed languages (<c>de</c>, <c>pt</c>, <c>zh-CN</c>) are rejected by <c>/language</c>
    /// and that <see cref="AccountLanguagePreferences.GetSupportedCultures"/> returns only <c>en</c> and <c>vi</c>.
    /// </summary>
    /// <param name="iso">The unsupported language code.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase("de")]
    [TestCase("pt")]
    [TestCase("zh-CN")]
    public async ValueTask RemovedLanguagesAreRejectedAsync(string iso)
    {
        var supported = AccountLanguagePreferences.GetSupportedCultures().Select(c => c.TwoLetterISOLanguageName).OrderBy(x => x).ToArray();
        Assert.That(supported, Is.EqualTo(new[] { "en", "vi" }));

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LanguageIsoCode = "en";
        var cultureBefore = player.Culture;
        var plugin = new ChangeLanguageChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, $"/language {iso}").ConfigureAwait(false);

        Assert.That(player.Culture, Is.EqualTo(cultureBefore));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("en"));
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

    /// <summary>
    /// Verifies that assigning an account with a removed language (<c>de</c>) falls back to English,
    /// while <c>vi</c> resolves to Vietnamese.
    /// </summary>
    [Test]
    public async ValueTask AccountAssignmentFallsBackRemovedLanguagesToEnglishAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var germanAccount = new Account { LoginName = "de_user", LanguageIsoCode = "de" };
        player.Account = germanAccount;
        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));

        var vietnameseAccount = new Account { LoginName = "vi_user", LanguageIsoCode = "vi" };
        player.Account = vietnameseAccount;
        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("vi"));
    }

    /// <summary>
    /// Verifies that Portuguese display names were removed from <see cref="ChangeLanguageChatCommandPlugIn.FormatLanguageLine"/>.
    /// </summary>
    [Test]
    public void FormatLanguageLine_DoesNotContainRemovedPortugueseNames()
    {
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt");
        var vi = System.Globalization.CultureInfo.GetCultureInfo("vi");
        var de = System.Globalization.CultureInfo.GetCultureInfo("de");
        var en = System.Globalization.CultureInfo.GetCultureInfo("en");

        Assert.Multiple(() =>
        {
            Assert.That(ChangeLanguageChatCommandPlugIn.FormatLanguageLine(pt, vi), Is.EqualTo($"  {pt.Name} - {pt.NativeName}"));
            Assert.That(ChangeLanguageChatCommandPlugIn.FormatLanguageLine(pt, de), Is.EqualTo($"  {pt.Name} - {pt.NativeName}"));
            Assert.That(ChangeLanguageChatCommandPlugIn.FormatLanguageLine(pt, pt), Is.EqualTo($"  {pt.Name} - {pt.NativeName}"));
            Assert.That(ChangeLanguageChatCommandPlugIn.FormatLanguageLine(en, pt), Is.EqualTo($"  {en.Name} - {en.NativeName}"));
        });
    }
}
