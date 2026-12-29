// <copyright file="ChatCommandListTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.Interfaces;

/// <summary>Tests for the list of commands and the group of packets to which its request belongs.</summary>
[TestFixture]
internal class ChatCommandListTests : HandlerTestBase
{
    private const string Request = "C1 F5 00";

    /// <summary>Each command has its own packet, with the texts of the language of the player.</summary>
    [Test]
    public async Task ListAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, ListCommand>();
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, HelpCommand>();
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var packets = await this.SendAsync(Request).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(2));
        Assert.That(packets[0][..9], Is.EqualTo(Hex("C2 01 F1 F5 01 00 02 00 01")));
        Assert.That(packets[1][..9], Is.EqualTo(Hex("C2 01 59 F5 01 01 02 00 00")));
        Assert.That(packets.Select(x => x.Length), Is.EqualTo(new[] { 345 + 152, 345 }));
        Assert.That((Read(packets[1], 9, 32), Read(packets[1], 41, 48), Read(packets[1], 89, 256)), Is.EqualTo(("/list", "List command", "Lists all the commands.")));
        var value = packets[0][345..];
        Assert.That((value[0], value[1], Read(value, 2, 32), Read(value, 34, 20)), Is.EqualTo(((byte)0, (byte)0, "CommandName", "command")));
        Assert.That(value[54..], Is.All.Zero);
    }

    /// <summary>Only the extended client knows the list.</summary>
    [Test]
    public async Task OtherClientAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, ListCommand>();
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync(Request).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Without a character there is no list, and nothing else happens.</summary>
    [Test]
    public async Task WithoutCharacterAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, ListCommand>();
        this.Player.ClientVersion = Extended;
        Assert.That(await this.SendAsync(Request).ConfigureAwait(false), Is.Empty);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        Assert.That(await this.SendAsync(Request).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>The kinds of values, their limits, also below 0, and what belongs together. Too long texts are cut at whole characters.</summary>
    [Test]
    public async Task ValuesAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        ChatCommandParameterInfo[] values =
        [
            new("Group", "group", typeof(byte), true, [], null, null, ChatCommandValueReference.ItemGroup, null),
            new("Number", "number", typeof(short), true, [], -5, 7, ChatCommandValueReference.ItemNumber, "Group"),
            new("Flag", "flag", typeof(bool), false, [], 1, null, ChatCommandValueReference.None, null),
            new("Color", string.Empty, typeof(string), false, ["red", "blue"], null, 4, ChatCommandValueReference.None, null),
        ];
        var packet = (await this.ShowAsync<IChatCommandListViewPlugIn>(x => x.ShowChatCommandListAsync([new("/x", new string('ệ', 20), "text", CharacterStatus.GameMaster, values)])).ConfigureAwait(false)).Single();
        Assert.That(packet[..9], Is.EqualTo(Hex("C2 03 B9 F5 01 00 01 20 04")));
        Assert.That(Read(packet, 41, 48), Is.EqualTo(new string('ệ', 16)));
        var entries = Enumerable.Range(0, 4).Select(i => packet.AsSpan(345 + (i * 152), 152).ToArray()).ToList();
        Assert.That(entries.Select(x => (x[0], x[1], x[102], x[103])), Is.EqualTo(new (byte, byte, byte, byte)[] { (1, 1, 7, 0), (1, 1, 8, 1), (0, 2, 0, 0), (0, 0, 0, 0) }));
        Assert.That((BinaryPrimitives.ReadInt64LittleEndian(entries[1].AsSpan(104)), BinaryPrimitives.ReadInt64LittleEndian(entries[1].AsSpan(112))), Is.EqualTo((-5L, 7L)));
        Assert.That(entries[2][104..120].Concat(entries[3][104..120]), Is.All.Zero);
        Assert.That((Read(entries[1], 120, 32), Read(entries[3], 54, 48), Read(entries[3], 34, 20)), Is.EqualTo(("Group", "red|blue", string.Empty)));
    }

    /// <summary>Each text is cut at the last whole character which fits.</summary>
    [Test]
    public async Task LongTextsAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var text = new string('ệ', 100);
        ChatCommandParameterInfo[] values = [new(text, text, typeof(string), true, ["x" + text], null, null, ChatCommandValueReference.None, text)];
        var packet = (await this.ShowAsync<IChatCommandListViewPlugIn>(x => x.ShowChatCommandListAsync([new(text, "x" + text, "xx" + text, CharacterStatus.Normal, values)])).ConfigureAwait(false)).Single();
        Assert.That((Read(packet, 9, 32), Read(packet, 41, 48), Read(packet, 89, 256)), Is.EqualTo((text[..10], "x" + text[..15], "xx" + text[..84])));
        var entry = packet[345..];
        Assert.That((Read(entry, 2, 32), Read(entry, 34, 20), Read(entry, 54, 48), Read(entry, 120, 32)), Is.EqualTo((text[..10], text[..6], "x" + text[..15], text[..10])));
    }

    /// <summary>The numbers for what a value stands for are the same in the game and in the packet.</summary>
    [Test]
    public void References() => Assert.That(
        Enum.GetValues<ChatCommandValueReference>().Select(x => (x.ToString(), (int)x)),
        Is.EqualTo(Enum.GetValues<Network.Packets.ServerToClient.ChatCommandValueReference>().Select(x => (x.ToString(), (int)x))));

    /// <summary>A packet can describe 255 values at most.</summary>
    [Test]
    public async Task TooManyValuesAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var values = Enumerable.Range(0, 300).Select(i => new ChatCommandParameterInfo($"v{i}", string.Empty, typeof(int), true, [], null, null, ChatCommandValueReference.None, null)).ToList();
        var packet = (await this.ShowAsync<IChatCommandListViewPlugIn>(x => x.ShowChatCommandListAsync([new("/x", "x", string.Empty, CharacterStatus.Normal, values)])).ConfigureAwait(false)).Single();
        Assert.That((packet.Length, packet[8], Read(packet, 345 + (254 * 152) + 2, 32)), Is.EqualTo((345 + (255 * 152), (byte)255, "v254")));
    }

    /// <summary>While a trade or crafting is open, only the list can be asked for.</summary>
    [Test]
    public async Task OpenWindowAsync()
    {
        await this.EnterWithProbesAsync(Extended).ConfigureAwait(false);
        this.Player.BackupInventory = new(this.Player.Inventory!);
        Assert.That(await this.GetHandledAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync(Request).ConfigureAwait(false), Has.Count.EqualTo(1));
        this.Player.BackupInventory = null;
        Assert.That(await this.GetHandledAsync().ConfigureAwait(false), Is.EqualTo(new byte[] { 0xFE, 0x24, 0x52, 0x54 }));
    }

    /// <summary>In the Arena only three packets behind the list work, whatever the client sends before the code.</summary>
    [Test]
    public async Task ArenaAsync()
    {
        this.World.Realm = RealmKind.Arena;
        await this.EnterWithProbesAsync(Extended).ConfigureAwait(false);
        Assert.That(await this.GetHandledAsync().ConfigureAwait(false), Is.EqualTo(new byte[] { 0x24, 0x52, 0x54 }));
        Assert.That(await this.SendAsync(Request).ConfigureAwait(false), Has.Count.EqualTo(1));
        await this.Connection.ReceiveAsync(Hex("C2 00 05 F5 FE")).ConfigureAwait(false);
        await this.Connection.ReceiveAsync(Hex("C2 00 05 F5 24")).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(ProbeHandler.TakeHandled(), Is.EqualTo(new byte[] { 0x24 }));
    }

    /// <summary>All packets behind the list share one limit. The list has none.</summary>
    [Test]
    public async Task TooOftenAsync()
    {
        await this.EnterWithProbesAsync(Extended).ConfigureAwait(false);
        await this.SendTooOftenAsync("C1 F5 FE", 40).ConfigureAwait(false);
        Assert.That(ProbeHandler.TakeHandled(), Has.Count.EqualTo(40));
        await this.Connection.ReceiveAsync(Hex("C1 04 F5 24")).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(ProbeHandler.TakeHandled(), Is.Empty);
        Assert.That(await this.SendAsync(Request).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>A packet which ends before its code does nothing.</summary>
    /// <param name="packet">The packet.</param>
    [TestCase("C1 03 F5")]
    [TestCase("C2 00 04 F5")]
    public async Task TooShortAsync(string packet)
    {
        await this.EnterWithProbesAsync(Extended).ConfigureAwait(false);
        await this.Connection.ReceiveAsync(Hex(packet)).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
        Assert.That(ProbeHandler.TakeHandled(), Is.Empty);
    }

    private static string Read(byte[] packet, int index, int length) => Encoding.UTF8.GetString(packet.AsSpan(index, length)).TrimEnd('\0');

    private async Task EnterWithProbesAsync(ClientVersion version)
    {
        this.World.PlugInManager.DeactivatePlugIn<HnmoTicketLoginHandlerPlugIn>();
        this.World.PlugInManager.DeactivatePlugIn<HnmoArenaTravelRequestHandlerPlugIn>();
        this.World.PlugInManager.DeactivatePlugIn<HnmoBugReportCommandHandlerPlugIn>();

        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, ListCommand>();
        this.World.PlugInManager.RegisterPlugIn<ISubPacketHandlerPlugIn, ProbeFE>();
        this.World.PlugInManager.RegisterPlugIn<ISubPacketHandlerPlugIn, Probe24>();
        this.World.PlugInManager.RegisterPlugIn<ISubPacketHandlerPlugIn, Probe52>();
        this.World.PlugInManager.RegisterPlugIn<ISubPacketHandlerPlugIn, Probe54>();
        await this.EnterAsync(version).ConfigureAwait(false);
        ProbeHandler.TakeHandled();
    }

    private async Task<List<byte>> GetHandledAsync()
    {
        foreach (var code in new[] { "FE", "24", "52", "54" })
        {
            await this.SendAsync($"C1 F5 {code}").ConfigureAwait(false);
        }

        return ProbeHandler.TakeHandled();
    }

    /// <summary>Remembers its code when it's asked.</summary>
    /// <param name="code">The code.</param>
    private abstract class ProbeHandler(byte code) : ISubPacketHandlerPlugIn
    {
        private static readonly List<byte> Handled = [];

        public byte Key => code;

        public bool IsEncryptionExpected => false;

        public static List<byte> TakeHandled()
        {
            lock (Handled)
            {
                List<byte> result = [.. Handled];
                Handled.Clear();
                return result;
            }
        }

        public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
        {
            lock (Handled)
            {
                Handled.Add(this.Key);
            }

            return default;
        }
    }

    [PlugIn]
    [Guid("3B0E5B0A-5D3C-4F0B-9B0E-6B7B0D8D1AFE")]
    [BelongsToGroup(0xF5)]
    private sealed class ProbeFE() : ProbeHandler(0xFE);

    [PlugIn]
    [Guid("3B0E5B0A-5D3C-4F0B-9B0E-6B7B0D8D1A24")]
    [BelongsToGroup(0xF5)]
    private sealed class Probe24() : ProbeHandler(0x24);

    [PlugIn]
    [Guid("3B0E5B0A-5D3C-4F0B-9B0E-6B7B0D8D1A52")]
    [BelongsToGroup(0xF5)]
    private sealed class Probe52() : ProbeHandler(0x52);

    [PlugIn]
    [Guid("3B0E5B0A-5D3C-4F0B-9B0E-6B7B0D8D1A54")]
    [BelongsToGroup(0xF5)]
    private sealed class Probe54() : ProbeHandler(0x54);
}
