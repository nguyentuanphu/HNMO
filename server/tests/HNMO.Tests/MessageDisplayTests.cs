// <copyright file="MessageDisplayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.Views;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;

/// <summary>Tests of <see cref="MessageDisplay"/>, and that the game server sends by it.</summary>
[TestFixture]
public class MessageDisplayTests
{
    /// <summary>A message is cut into parts of at most 241 bytes; nothing gets lost.</summary>
    /// <param name="sign">The sign which the message repeats.</param>
    /// <param name="count">How often.</param>
    /// <param name="parts">The expected number of parts.</param>
    [TestCase("a", 0, 0)]
    [TestCase("a", 241, 1)]
    [TestCase("a", 242, 2)]
    [TestCase("ạ", 80, 1)]
    [TestCase("ạ", 100, 2)]
    [TestCase("ạ", 300, 4)]
    [TestCase("\U0001F600", 100, 2)]
    public void SplitsByBytes(string sign, int count, int parts)
    {
        var message = string.Concat(Enumerable.Repeat(sign, count));
        var result = MessageDisplay.Split(message).ToList();
        Assert.That(result, Has.Count.EqualTo(parts));
        Assert.That(string.Concat(result), Is.EqualTo(message));
        Assert.That(result.All(part => Encoding.UTF8.GetByteCount(part) <= MessageDisplay.MaximumBytes), Is.True);
        Assert.That(result.Any(part => part.Contains('\uFFFD') || char.IsHighSurrogate(part[^1])), Is.False, "No sign is cut in two.");
    }

    /// <summary>Only the clients before season 1 show golden text in place of running text.</summary>
    [Test]
    public void OldClientsShowGoldenText()
    {
        Assert.That(MessageDisplay.ShownAs(MessageType.SlideNotice, 0), Is.EqualTo(MessageType.GoldenCenter));
        Assert.That(MessageDisplay.ShownAs(MessageType.SlideNotice, 6), Is.EqualTo(MessageType.SlideNotice));
        Assert.That(MessageDisplay.ShownAs(MessageType.BlueNormal, 0), Is.EqualTo(MessageType.BlueNormal));
    }

    /// <summary>
    /// A long Vietnamese message has fewer characters than the limit but more bytes: it reaches the player in parts.
    /// It used to fail, and the player saw nothing.
    /// </summary>
    /// <param name="season">The season of the client.</param>
    /// <param name="episode">The episode of the client.</param>
    /// <param name="type">The way to show it.</param>
    [TestCase(6, 3, MessageType.GoldenCenter)]
    [TestCase(6, 3, MessageType.SlideNotice)]
    [TestCase(0, 97, MessageType.BlueNormal)]
    public async ValueTask ALongVietnameseMessageIsSentInPartsAsync(byte season, byte episode, MessageType type)
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer(new ClientVersion(season, episode, ClientLanguage.English));
        await new ShowMessagePlugIn(player).ShowMessageAsync(new string('ạ', 100), type).ConfigureAwait(false);

        var data = output.ToArray();
        var text = Encoding.UTF8.GetString(data);
        Assert.That(text.Count(c => c == 'ạ'), Is.EqualTo(100));
        Assert.That(data[1], Is.LessThan(data.Length), "The first packet isn't the only one.");
    }
}
