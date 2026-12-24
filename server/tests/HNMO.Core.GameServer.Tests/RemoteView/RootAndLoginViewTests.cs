// <copyright file="RootAndLoginViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence.BasicModel;

/// <summary>Tests messages, the chat, drinks and the login.</summary>
[TestFixture]
internal class RootAndLoginViewTests : ViewTestBase
{
    /// <summary>Season clients get a sign in front of messages. Others know no sliding notice.</summary>
    /// <param name="season">The season of the client.</param>
    /// <param name="type">The kind of the message.</param>
    /// <param name="expected">The expected packet.</param>
    [TestCase(6, MessageType.GoldenCenter, "C1 10 0D 00 30 30 30 30 30 30 30 30 30 48 69 00")]
    [TestCase(106, MessageType.BlueNormal, "C1 10 0D 01 30 30 30 30 30 30 30 30 30 48 69 00")]
    [TestCase(6, MessageType.GuildNotice, "C1 10 0D 02 30 30 30 30 30 30 30 30 30 48 69 00")]
    [TestCase(1, MessageType.GoldenCenter, "C1 10 0D 00 30 30 30 30 30 30 30 30 30 48 69 00")]
    [TestCase(0, MessageType.BlueNormal, "C1 07 0D 01 48 69 00")]
    [TestCase(0, MessageType.SlideNotice, "C1 07 0D 00 48 69 00")]
    public async Task MessageAsync(int season, MessageType type, string expected)
    {
        this.Player.ClientVersion = new((byte)season, 3, ClientLanguage.English);
        Assert.That(await this.ShowOneAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync("Hi", type)).ConfigureAwait(false), Is.EqualTo(Hex(expected)));
        Assert.That(await this.ShowAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(string.Empty, type)).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.ShowAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(null!, type)).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A sliding notice has a color, and no sign in front of the text.</summary>
    [Test]
    public async Task SlideNoticeAsync()
    {
        HNMO.Network.Packets.ServerToClient.SlideNoticeRef packet = await this.ShowOneAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync("Hi", MessageType.SlideNotice)).ConfigureAwait(false);
        Assert.That((packet.Header.Code, packet.Color, packet.Speed, packet.LoopDelay, packet.Message), Is.EqualTo(((byte)0x0D, uint.MaxValue, (byte)0, (ushort)0, "Hi")));
    }

    /// <summary>The vector MSG-CHUNK-01: long texts are divided between two characters, and nothing is lost.</summary>
    /// <param name="character">The character of which the text consists.</param>
    [TestCase("a")]
    [TestCase("ế")]
    [TestCase("😀")]
    public async Task LongMessageAsync(string character)
    {
        var text = string.Concat(Enumerable.Repeat(character, 300));
        var size = Encoding.UTF8.GetByteCount(character);
        var packets = await this.ShowAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal)).ConfigureAwait(false);
        Assert.That(packets[0], Has.Length.EqualTo(4 + 9 + (241 / size * size) + 1));
        Assert.That(packets, Has.Count.EqualTo(((300 * size) + (241 / size * size) - 1) / (241 / size * size)));
        Assert.That(string.Concat(packets.Select(x => Encoding.UTF8.GetString(x.AsSpan(13, x.Length - 14)))), Is.EqualTo(text));
    }

    /// <summary>The notice of a block is sent to every client, as UTF-8.</summary>
    /// <param name="season">The season of the client.</param>
    /// <returns>The task.</returns>
    [TestCase(0)]
    [TestCase(6)]
    [TestCase(106)]
    public async Task BanNoticeAsync(int season)
    {
        this.Player.ClientVersion = new((byte)season, 3, ClientLanguage.English);
        var content = await this.ShowOneAsync<IHnmoBanNoticeViewPlugIn>(x => x.SendBanNoticeAsync("""{"reasonVi":"Lý do"}""")).ConfigureAwait(false);
        Assert.That(Convert.ToHexString(content[..5]), Is.EqualTo($"C200{content.Length:X2}F529"));
        Assert.That(Encoding.UTF8.GetString(content[5..]).TrimEnd('\0'), Is.EqualTo("""{"reasonVi":"Lý do"}"""));
    }

    /// <summary>The client knows two kinds of chat. The text tells the others apart.</summary>
    /// <param name="type">The kind of the message.</param>
    /// <param name="text">The text.</param>
    /// <param name="code">The expected kind of the packet.</param>
    /// <param name="expected">The expected text.</param>
    [TestCase(ChatMessageType.Normal, "Hi", 0, "Hi")]
    [TestCase(ChatMessageType.Whisper, "Hi", 2, "Hi")]
    [TestCase(ChatMessageType.Guild, "@Hi", 0, "@Hi")]
    [TestCase(ChatMessageType.Normal, "$Hi", 0, "$Hi")]
    [TestCase(ChatMessageType.Gens, "$Hi", 0, "$$Hi")]
    [TestCase(ChatMessageType.Gens, "Hi", 0, "Hi")]
    public async Task ChatAsync(ChatMessageType type, string text, int code, string expected)
    {
        var packet = await this.ShowOneAsync<IChatViewPlugIn>(x => x.ChatMessageAsync(text, "Bob", type)).ConfigureAwait(false);
        Assert.That(packet, Is.EqualTo((byte[])[0xC1, (byte)(14 + expected.Length), (byte)code, .. "Bob"u8, 0, 0, 0, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(expected), 0]));
    }

    /// <summary>Only two drinks have an effect which the client shows.</summary>
    /// <param name="group">The group of the item.</param>
    /// <param name="number">Its number.</param>
    /// <param name="level">Its level.</param>
    /// <param name="expected">The expected packet, if there is one.</param>
    [TestCase(14, 9, 0, "C3 06 29 00 2C 01")]
    [TestCase(14, 9, 1, "C3 06 29 00 2C 01")]
    [TestCase(14, 7, 1, "C3 06 29 4D 2C 01")]
    [TestCase(14, 7, 0, null)]
    [TestCase(14, 8, 1, null)]
    [TestCase(13, 9, 0, null)]
    public async Task DrinkAsync(int group, int number, int level, string? expected)
    {
        var item = new Item { Id = Guid.NewGuid(), Level = (byte)level, Definition = new ItemDefinition { Id = Guid.NewGuid(), Group = (byte)group, Number = (short)number } };
        var packets = await this.ShowAsync<IConsumeSpecialItemPlugIn>(x => x.ConsumeSpecialItemAsync(item, 300)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(expected is null ? [] : new[] { Hex(expected) }));
    }

    /// <summary>The first packet tells the client its number and its version.</summary>
    [Test]
    public async Task LoginWindowAsync()
    {
        var version = new ClientVersion(6, 4, ClientLanguage.Vietnamese);
        ClientVersionResolver.Register("10499"u8.ToArray(), version);
        this.Player.ClientVersion = version;
        Assert.That(await this.ShowOneAsync<IShowLoginWindowPlugIn>(x => x.ShowLoginWindowAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 0C F1 00 01 02 00 31 30 34 39 39")));
    }

    /// <summary>The client knows the numbers of the results.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(LoginResult.InvalidPassword, 0)]
    [TestCase(LoginResult.Ok, 1)]
    [TestCase(LoginResult.TemporaryBlocked, 14)]
    [TestCase(LoginResult.BadCountry, 210)]
    public async Task LoginResultAsync(LoginResult result, int expected)
        => Assert.That(await this.ShowOneAsync<IShowLoginResultPlugIn>(x => x.ShowLoginResultAsync(result)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 5, 0xF1, 1, (byte)expected]));

    /// <summary>The client learns where it goes after a logout.</summary>
    /// <param name="type">The place.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(LogoutType.CloseGame, 0)]
    [TestCase(LogoutType.BackToCharacterSelection, 1)]
    [TestCase(LogoutType.BackToServerSelection, 2)]
    public async Task LogoutAsync(LogoutType type, int expected)
        => Assert.That(await this.ShowOneAsync<ILogoutPlugIn>(x => x.LogoutAsync(type)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC3, 5, 0xF1, 2, (byte)expected]));

    /// <summary>After the client has gone, nothing is sent any more.</summary>
    [Test]
    public async Task WithoutConnectionAsync()
    {
        var view = this.Player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!;
        await this.Player.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.LoginScreen).ConfigureAwait(false);
        await this.Player.DisposeAsync().ConfigureAwait(false);
        await view.ShowMessageAsync("Hi", MessageType.BlueNormal).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
    }
}
