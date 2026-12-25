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
}
