// <copyright file="DiscordHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Text;
using HNMO.GameLogic;
using HNMO.GameLogic.AccountLinking;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Tests for the packets about Discord.</summary>
[TestFixture]
internal class DiscordHandlerTests : HandlerTestBase
{
    /// <summary>What a client is told before, during and after a link.</summary>
    [Test]
    public async Task LinkAsync()
    {
        this.World.DiscordSettings = new Settings();
        await this.EnterAsync(Extended).ConfigureAwait(false);
        Assert.That((await this.SendAsync("C1 F5 02").ConfigureAwait(false)).Single(), Is.EqualTo(Hex("C1 E0 F5 03").Concat(new byte[220])), "It's switched off.");
        Assert.That((await this.SendAsync("C1 F5 04").ConfigureAwait(false)).Single()[4], Is.EqualTo((byte)LinkCodeResult.NotAvailable));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new DiscordIntegrationFeaturePlugIn
        {
            Configuration = new()
            {
                RichPresenceApplicationId = "123456789012345678901",
                RichPresenceLargeImageKey = "large",
                RichPresenceSmallImageKey = "small",
                InviteUrl = "https://example.org/invite",
            },
        });
        var info = (await this.SendAsync("C1 F5 02").ConfigureAwait(false)).Single();
        Assert.That(info[..8], Is.EqualTo(Hex("C1 E0 F5 03 00 01 00 01")));
        Assert.That((info.Length, Read(info, 8, 20), Read(info, 28, 32), Read(info, 60, 32)), Is.EqualTo((224, "12345678901234567890", "large", "small")));
        Assert.That((Read(info, 92, 100), Read(info, 192, 32)), Is.EqualTo(("https://example.org/invite", string.Empty)));

        var packet = (await this.SendAsync("C1 F5 04").ConfigureAwait(false)).Single();
        var code = Read(packet, 5, 10);
        Assert.That((packet.Length, packet[4], code.Length, packet[15]), Is.EqualTo((16, (byte)0, 8, (byte)10)));
        Assert.That((await this.SendAsync("C1 F5 04").ConfigureAwait(false)).Single(), Is.EqualTo(Hex("C1 10 F5 05 02 00 00 00 00 00 00 00 00 00 00 00")));

        await new AccountLinkService(this.World).CompleteLinkAsync("discord", code, "77", "bobby").ConfigureAwait(false);
        info = (await this.SendAsync("C1 F5 02").ConfigureAwait(false)).Single();
        Assert.That((info[4], Read(info, 192, 32)), Is.EqualTo(((byte)1, "bobby")));
        info = (await this.SendAsync("C1 F5 06").ConfigureAwait(false)).Single();
        Assert.That((info[3], info[4], Read(info, 192, 32)), Is.EqualTo(((byte)3, (byte)0, string.Empty)));
    }

    /// <summary>V-06: the bytes of a code. Without one there is no time either.</summary>
    [Test]
    public async Task CodeAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var packets = await this.ShowAsync<IDiscordIntegrationViewPlugIn>(x => x.ShowLinkCodeAsync(LinkCodeResult.Success, "AB12CD", TimeSpan.FromMinutes(10))).ConfigureAwait(false);
        Assert.That(packets.Single(), Is.EqualTo(Hex("C1 10 F5 05 00 41 42 31 32 43 44 00 00 00 00 0A")));
        packets = await this.ShowAsync<IDiscordIntegrationViewPlugIn>(x => x.ShowLinkCodeAsync(LinkCodeResult.NotAvailable, string.Empty, TimeSpan.FromMinutes(10))).ConfigureAwait(false);
        Assert.That(packets.Single(), Is.EqualTo(Hex("C1 10 F5 05 01 00 00 00 00 00 00 00 00 00 00 00")));
    }

    /// <summary>A message from Discord has its own packet as soon as the client has asked once.</summary>
    [Test]
    public async Task MessageAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var isShown = true;
        async ValueTask ShowAsync(IDiscordIntegrationViewPlugIn view) => isShown = await view.TryShowExternalChatMessageAsync(ExternalChatScope.Alliance, "bobby", "Hi").ConfigureAwait(false);
        Assert.That(await this.ShowAsync<IDiscordIntegrationViewPlugIn>(ShowAsync).ConfigureAwait(false), Is.Empty);
        Assert.That(isShown, Is.False);
        await this.SendAsync("C1 F5 02").ConfigureAwait(false);
        var packet = (await this.ShowAsync<IDiscordIntegrationViewPlugIn>(ShowAsync).ConfigureAwait(false)).Single();
        Assert.That(isShown, Is.True);
        Assert.That(packet[..7], Is.EqualTo(Hex("C2 00 3A F5 07 00 01")));
        Assert.That((packet.Length, Read(packet, 7, 48), Read(packet, 55, 3)), Is.EqualTo((58, "bobby", "Hi")));
    }

    /// <summary>In the chat of a guild or an alliance, a name with a mark is one from Discord. Its message loses the mark of the chat.</summary>
    /// <param name="type">The kind of chat.</param>
    /// <param name="sender">The sender.</param>
    /// <param name="message">The message.</param>
    /// <param name="scope">The scope in the packet; <c>null</c> for a usual message.</param>
    /// <param name="expected">The message which is sent.</param>
    /// <returns>The task.</returns>
    [TestCase(ChatMessageType.Guild, "@bobby", "@Hi", 0, "Hi")]
    [TestCase(ChatMessageType.Guild, "@bobby", "Hi", 0, "Hi")]
    [TestCase(ChatMessageType.Alliance, "@bobby", "@@Hi", 1, "Hi")]
    [TestCase(ChatMessageType.Alliance, "@bobby", "@Hi", 1, "@Hi")]
    [TestCase(ChatMessageType.Guild, "bobby", "@Hi", null, "@Hi")]
    [TestCase(ChatMessageType.Party, "@bobby", "~Hi", null, "~Hi")]
    public async Task ChatAsync(ChatMessageType type, string sender, string message, int? scope, string expected)
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        Assert.That((await ShowAsync().ConfigureAwait(false))[2], Is.Zero, "The client doesn't know the packet yet.");
        await this.SendAsync("C1 F5 02").ConfigureAwait(false);
        var packet = await ShowAsync().ConfigureAwait(false);
        if (scope is null)
        {
            Assert.That((packet[2], Read(packet, 13, expected.Length)), Is.EqualTo(((byte)0, expected)));
        }
        else
        {
            Assert.That((packet[3], packet[6], Read(packet, 7, 48), Read(packet, 55, packet.Length - 55)), Is.EqualTo(((byte)0xF5, (byte)scope, "bobby", expected)));
        }

        async Task<byte[]> ShowAsync() => (await this.ShowAsync<IChatViewPlugIn>(x => x.ChatMessageAsync(message, sender, type)).ConfigureAwait(false)).Single();
    }

    /// <summary>The numbers are the same in the game and in the packets.</summary>
    [Test]
    public void Numbers()
    {
        Assert.That(
            Enum.GetValues<LinkCodeResult>().Select(x => (x.ToString(), (int)x)),
            Is.EqualTo(Enum.GetValues<Network.Packets.ServerToClient.DiscordLinkCode.DiscordLinkCodeResult>().Select(x => (x.ToString(), (int)x))));
        Assert.That(
            Enum.GetValues<ExternalChatScope>().Select(x => (x.ToString(), (int)x)),
            Is.EqualTo(Enum.GetValues<Network.Packets.ServerToClient.ExternalChatMessage.ExternalChatScope>().Select(x => (x.ToString(), (int)x))));
    }

    /// <summary>Only the extended client can ask, and only with a character.</summary>
    [Test]
    public async Task NobodyElseAsync()
    {
        this.Player.ClientVersion = Extended;
        foreach (var code in new[] { "02", "04", "06" })
        {
            Assert.That(await this.SendAsync($"C1 F5 {code}").ConfigureAwait(false), Is.Empty);
        }

        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        foreach (var code in new[] { "02", "04", "06" })
        {
            Assert.That(await this.SendAsync($"C1 F5 {code}").ConfigureAwait(false), Is.Empty);
        }
    }

    private static string Read(byte[] packet, int index, int length) => Encoding.UTF8.GetString(packet.AsSpan(index, length)).TrimEnd('\0');

    private sealed class Settings : IDiscordSettings
    {
        public ValueTask<DiscordIntegrationInfo> GetInfoAsync(Player player) => new(new DiscordIntegrationInfo
        {
            IsGuildChatBridged = true,
            IsWorldChatBridged = true,
        });
    }
}
