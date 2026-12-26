// <copyright file="ChatCommandRangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Views;
using Moq;

/// <summary>
/// Verifies that <see cref="System.ComponentModel.DataAnnotations.RangeAttribute"/> limits on chat command
/// arguments are enforced when parsing commands.
/// </summary>
[TestFixture]
public sealed class ChatCommandRangeTests
{
    /// <summary>
    /// Verifies that out-of-range values are rejected (both EN and VI messages) and in-range values are accepted.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TryParseArguments_EnforcesRangeAttributesAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo("en");

        Assert.That(await "/pk Hero 1 0".TryParseArgumentsAsync<PkChatCommandArgs>(player).ConfigureAwait(false), Is.Null);
        Assert.That(await "/pk Hero 1 -5".TryParseArgumentsAsync<PkChatCommandArgs>(player).ConfigureAwait(false), Is.Null);
        var pkOk = await "/pk Hero 1 1".TryParseArgumentsAsync<PkChatCommandArgs>(player).ConfigureAwait(false);
        Assert.That(pkOk, Is.Not.Null);
        Assert.That(pkOk!.Count, Is.EqualTo(1));

        Assert.That(await "/chatbanchar Hero 0".TryParseArgumentsAsync<ChatBanCharChatCommandArgs>(player).ConfigureAwait(false), Is.Null);
        var banOk = await "/chatbanchar Hero 5".TryParseArgumentsAsync<ChatBanCharChatCommandArgs>(player).ConfigureAwait(false);
        Assert.That(banOk, Is.Not.Null);
        Assert.That(banOk!.DurationMinutes, Is.EqualTo(5));

        Assert.That(await "/setmoney -1 Hero".TryParseArgumentsAsync<SetMoneyChatCommandPlugIn.Arguments>(player).ConfigureAwait(false), Is.Null);
        var moneyOk = await "/setmoney 0 Hero".TryParseArgumentsAsync<SetMoneyChatCommandPlugIn.Arguments>(player).ConfigureAwait(false);
        Assert.That(moneyOk, Is.Not.Null);
        Assert.That(moneyOk!.Amount, Is.Zero);

        Assert.That(await "/setresets -1 Hero".TryParseArgumentsAsync<SetResetsChatCommandPlugIn.Arguments>(player).ConfigureAwait(false), Is.Null);
        var resetsOk = await "/setresets 0 Hero".TryParseArgumentsAsync<SetResetsChatCommandPlugIn.Arguments>(player).ConfigureAwait(false);
        Assert.That(resetsOk, Is.Not.Null);
        Assert.That(resetsOk!.Resets, Is.Zero);

        var showMessage = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        showMessage.Verify(
            v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("between 1 and", StringComparison.Ordinal)), HNMO.Interfaces.MessageType.BlueNormal),
            Times.AtLeastOnce);

        player.Culture = CultureInfo.GetCultureInfo("vi");
        Assert.That(await "/pk Hero 1 0".TryParseArgumentsAsync<PkChatCommandArgs>(player).ConfigureAwait(false), Is.Null);
        showMessage.Verify(
            v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("từ 1 đến", StringComparison.Ordinal)), HNMO.Interfaces.MessageType.BlueNormal),
            Times.AtLeastOnce);
    }

    /// <summary>
    /// A game master can set a stat above 65,535, up to the last value which counts every point. A larger number is refused with
    /// the range, not with "wrong type"; so are points above 65,535 for one /add.
    /// </summary>
    /// <param name="culture">The language of the player.</param>
    /// <param name="setRange">The end of the text about /set.</param>
    /// <param name="addRange">The end of the text about /add.</param>
    /// <returns>A task.</returns>
    [TestCase("en", "between 0 and 16777216.", "between 0 and 65535.")]
    [TestCase("vi", "từ 0 đến 16777216.", "từ 0 đến 65535.")]
    [TestCase("de", "zwischen 0 und 16777216 liegen.", "zwischen 0 und 65535 liegen.")]
    public async Task NumbersAboveTheRangeAreRefusedWithTheRangeAsync(string culture, string setRange, string addRange)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo(culture);
        var texts = new List<string>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(view => view.ShowMessageAsync(It.IsAny<string>(), It.IsAny<HNMO.Interfaces.MessageType>()))
            .Callback<string, HNMO.Interfaces.MessageType>((text, _) => texts.Add(text));

        foreach (var amount in new[] { 65536, 300000, 16777216 })
        {
            var arguments = await $"/set str {amount}".TryParseArgumentsAsync<SetStatChatCommandPlugIn.Arguments>(player).ConfigureAwait(false);
            Assert.That(arguments?.Amount, Is.EqualTo(amount));
        }

        Assert.That(texts, Is.Empty);
        foreach (var amount in new[] { "16777217", "99999999999" })
        {
            Assert.That(await $"/set str {amount}".TryParseArgumentsAsync<SetStatChatCommandPlugIn.Arguments>(player).ConfigureAwait(false), Is.Null);
        }

        Assert.That(await "/add str 65536".TryParseArgumentsAsync<AddStatChatCommandPlugIn.Arguments>(player).ConfigureAwait(false), Is.Null);
        Assert.That(texts, Has.Count.EqualTo(3));
        Assert.That(texts[0], Does.EndWith(setRange));
        Assert.That(texts[1], Does.EndWith(setRange));
        Assert.That(texts[2], Does.EndWith(addRange));
        Assert.That((await "/add str 65535".TryParseArgumentsAsync<AddStatChatCommandPlugIn.Arguments>(player).ConfigureAwait(false))?.Amount, Is.EqualTo(65535));
    }
}
