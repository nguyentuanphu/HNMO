// <copyright file="Batch13Utf8ProtocolTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Text;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.Packets;

/// <summary>Verifies UTF-8 multi-byte safety (Vietnamese, CJK, emoji) across packet string writers, Fit(), chat, messages, guild, and mail views.</summary>
[TestFixture]
internal class Batch13Utf8ProtocolTests : ViewTestBase
{
    private const string VietnameseSample = "Tiếng Việt có dấu đ Đ ệ ộ ữ";
    private const string CjkSample = "日本語テスト漢字文字";
    private const string EmojiSample = "😀🎮🔥💎🚀✨";

    /// <summary>WriteString never throws and never emits invalid UTF-8 / U+FFFD at any byte budget for Vietnamese, CJK, or emoji.</summary>
    /// <param name="input">The sample multi-byte string.</param>
    [TestCase(VietnameseSample)]
    [TestCase(CjkSample)]
    [TestCase(EmojiSample)]
    [TestCase("a")]
    [TestCase("")]
    public void WriteStringTruncatesOnWholeCodepointBoundaries(string input)
    {
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        for (var size = 0; size <= 40; size++)
        {
            Span<byte> buf = new byte[size];
            buf.Fill(0xAA);
            buf.WriteString(input, Encoding.UTF8);

            var nulIndex = buf.IndexOf((byte)0);
            var payload = nulIndex >= 0 ? buf[..nulIndex] : buf;
            var decoded = strictUtf8.GetString(payload);

            Assert.That(decoded, Does.Not.Contain('\uFFFD'), $"size={size}");
            Assert.That(input.StartsWith(decoded, StringComparison.Ordinal), Is.True, $"size={size}");
            if (nulIndex >= 0)
            {
                for (var i = nulIndex; i < size; i++)
                {
                    Assert.That(buf[i], Is.EqualTo(0), $"trailing byte not cleared at {i} for size={size}");
                }
            }
        }
    }

    /// <summary>EncodingExtensions.GetCharacterCountOfMaxByteCount handles null, empty, zero, and negative budgets safely without splitting surrogate pairs.</summary>
    [Test]
    public void FitAndGetCharacterCountHandleBoundaryInputs()
    {
        Assert.That(Encoding.UTF8.GetCharacterCountOfMaxByteCount(null!, 10), Is.EqualTo(0));
        Assert.That(Encoding.UTF8.GetCharacterCountOfMaxByteCount(string.Empty, 10), Is.EqualTo(0));
        Assert.That(Encoding.UTF8.GetCharacterCountOfMaxByteCount(VietnameseSample, 0), Is.EqualTo(0));
        Assert.That(Encoding.UTF8.GetCharacterCountOfMaxByteCount(VietnameseSample, -5), Is.EqualTo(0));
        Assert.That(EmojiSample[..Encoding.UTF8.GetCharacterCountOfMaxByteCount(EmojiSample, 3)], Is.EqualTo(string.Empty));
        Assert.That(EmojiSample[..Encoding.UTF8.GetCharacterCountOfMaxByteCount(EmojiSample, 4)], Is.EqualTo("😀"));
        Assert.That(EmojiSample[..Encoding.UTF8.GetCharacterCountOfMaxByteCount(EmojiSample, 7)], Is.EqualTo("😀"));
        Assert.That(EmojiSample[..Encoding.UTF8.GetCharacterCountOfMaxByteCount(EmojiSample, 8)], Is.EqualTo("😀🎮"));
    }

    /// <summary>ChatViewPlugIn safely fits oversized Vietnamese/emoji senders and messages (including Gens '$' prefix) into C1 ChatMessage frames.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChatViewHandlesOversizedMultiByteMessagesAndSendersAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var chatView = this.Player.ViewPlugIns.GetPlugIn<IChatViewPlugIn>()!;

        var longSender = "ĐệNhấtHiệpKhách";
        var longVn = string.Concat(Enumerable.Repeat(VietnameseSample + " ", 15));
        var longEmoji = string.Concat(Enumerable.Repeat(EmojiSample, 30));
        var longGens = "$" + string.Concat(Enumerable.Repeat("ệ", 100));

        await chatView.ChatMessageAsync(longVn, longSender, ChatMessageType.Normal).ConfigureAwait(false);
        await chatView.ChatMessageAsync(longEmoji, longSender, ChatMessageType.Whisper).ConfigureAwait(false);
        await chatView.ChatMessageAsync(longGens, longSender, ChatMessageType.Gens).ConfigureAwait(false);

        var packets = this.Connection.TakePackets();
        Assert.That(packets, Has.Count.EqualTo(3));
        foreach (var packet in packets)
        {
            Assert.That(packet.Length, Is.LessThanOrEqualTo(byte.MaxValue));
            var sender = packet.AsSpan().ExtractString(3, 10, strictUtf8);
            var message = packet.AsSpan().ExtractString(13, packet.Length - 13, strictUtf8);
            Assert.That(sender, Does.Not.Contain('\uFFFD'));
            Assert.That(message, Does.Not.Contain('\uFFFD'));
        }
    }

    /// <summary>ShowMessagePlugIn splits long Vietnamese/CJK/emoji notices without invalid UTF-8 bytes or exceeding C1 size.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShowMessageSplitsLongMultiByteNoticesCleanlyAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var view = this.Player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!;
        var longText = string.Concat(Enumerable.Repeat($"{VietnameseSample} {CjkSample} {EmojiSample} ", 6));

        await view.ShowMessageAsync(longText, MessageType.BlueNormal).ConfigureAwait(false);
        var packets = this.Connection.TakePackets();
        Assert.That(packets.Count, Is.GreaterThan(1));

        foreach (var packet in packets)
        {
            Assert.That(packet.Length, Is.LessThanOrEqualTo(byte.MaxValue));
            _ = strictUtf8.GetString(packet.AsSpan(4, packet.Length - 4));
        }
    }

    /// <summary>Messenger and Guild list views serialize multi-byte Vietnamese/emoji names and subjects without throwing or producing invalid UTF-8.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MessengerAndGuildViewsSerializeMultiByteNamesAndSubjectsSafelyAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        var letter = new LetterHeader
        {
            SenderName = "ĐệNhấtHiệp",
            Subject = string.Concat(Enumerable.Repeat("ệộữ", 30)),
            LetterDate = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc),
        };
        await this.Player.ViewPlugIns.GetPlugIn<IAddToLetterListPlugIn>()!.AddToLetterListAsync(letter, 0, true).ConfigureAwait(false);

        var guildView = this.Player.ViewPlugIns.GetPlugIn<IShowGuildListPlugIn>()!;
        var members = new[] { new GuildListEntry { PlayerName = "NguyễnVănĐệ", ServerId = 0, PlayerPosition = GuildPosition.GuildMaster } };
        var guild = new HNMO.Interfaces.Guild { Name = "BangHộiViệt", Score = 42, Hostility = new HNMO.Interfaces.Guild { Name = "ĐịchThủ😀" } };
        await guildView.ShowGuildListAsync(members, guild).ConfigureAwait(false);

        var packets = this.Connection.TakePackets();
        Assert.That(packets, Has.Count.EqualTo(2));
        foreach (var packet in packets)
        {
            Assert.That(packet.Length, Is.GreaterThan(3));
            Assert.That(() => strictUtf8.GetString(packet.AsSpan().ExtractString(3, packet.Length - 3, strictUtf8) is var s ? Encoding.UTF8.GetBytes(s) : []), Throws.Nothing);
        }
    }
}
