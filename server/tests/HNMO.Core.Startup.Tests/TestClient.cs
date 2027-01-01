// <copyright file="TestClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using HNMO.Core.PlugIns;
using HNMO.Network;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Network.Xor;
using HNMO.Persistence.Initialization.Tests;
using Microsoft.Extensions.Logging.Abstractions;
using Pipelines.Sockets.Unofficial;

/// <summary>A client which talks with a game server through its real port, with the encryption of its version.</summary>
internal sealed class TestClient : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly ConcurrentQueue<byte[]> _packets = [];
    private readonly Channel<byte[]> _channel = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });
    private readonly byte[] _version;

    private DateTime _lastPing;

    private TestClient(Socket socket, INetworkEncryptionFactoryPlugIn encryption, string version)
    {
        this._version = Encoding.ASCII.GetBytes(version);
        var pipe = SocketConnection.Create(socket);
        this.Connection = new Connection(pipe, encryption.CreateDecryptor(pipe.Input, DataDirection.ServerToClient), encryption.CreateEncryptor(pipe.Output, DataDirection.ClientToServer), NullLogger<Connection>.Instance);
        this.Connection.PacketReceived += packet =>
        {
            var copy = packet.ToArray();
            this._packets.Enqueue(copy);
            this._channel.Writer.TryWrite(copy);
            return ValueTask.CompletedTask;
        };
        _ = this.Connection.BeginReceiveAsync();
    }

    /// <summary>Gets the connection, to send packets.</summary>
    public IConnection Connection { get; }

    /// <summary>Gets the first code of a walk. It's another one for the oldest version.</summary>
    public byte WalkCode => this._version[0] == (byte)'0' ? (byte)0x10 : (byte)0xD4;

    /// <summary>Gets the code of a hit. It's another one for the oldest version, too.</summary>
    public byte HitCode => this._version[0] == (byte)'0' ? (byte)0x15 : (byte)0x11;

    /// <summary>Gets a value indicating whether the client has the extended packets.</summary>
    public bool IsExtended => this._version[0] == (byte)'2';

    /// <summary>Gets the length of an item in the packets of versions which aren't extended.</summary>
    public int ItemLength => this._version[0] == (byte)'0' ? 4 : 12;

    /// <summary>Gets the messages which came and nobody waited for, to explain a failure.</summary>
    public string Messages => string.Join(" | ", this._packets.Where(x => x[2] == 0x0D).Select(x => string.Concat(Encoding.UTF8.GetString(x.AsSpan(3)).Where(c => !char.IsControl(c)))));

    /// <summary>Gets the codes of all packets which came, in their order.</summary>
    public string History => string.Join(' ', this._packets.Select(GetCode));

    /// <summary>Connects to a game server.</summary>
    /// <param name="port">The port.</param>
    /// <param name="encryption">The encryption.</param>
    /// <param name="version">The version.</param>
    /// <returns>The client.</returns>
    public static async Task<TestClient> ConnectAsync(int port, INetworkEncryptionFactoryPlugIn encryption, string version)
    {
        var result = await ConnectSilentlyAsync(port, encryption, version).ConfigureAwait(false);
        var hello = await result.WaitForAsync("F100").ConfigureAwait(false);
        Assert.That(Encoding.ASCII.GetString(hello, 7, 5), Is.EqualTo(version));
        return result;
    }

    /// <summary>Connects to a server which doesn't begin to talk by itself.</summary>
    /// <param name="port">The port.</param>
    /// <param name="encryption">The encryption.</param>
    /// <param name="version">The version.</param>
    /// <returns>The client.</returns>
    public static async Task<TestClient> ConnectSilentlyAsync(int port, INetworkEncryptionFactoryPlugIn encryption, string version)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        return new TestClient(socket, encryption, version);
    }

    /// <summary>Waits for a packet, and forgets all which came before it.</summary>
    /// <param name="code">The code in hexadecimal digits, with the second code if the packet has one.</param>
    /// <returns>The packet.</returns>
    public async Task<byte[]> WaitForAsync(string code)
    {
        var skipped = new List<string>();
        using var cts = new CancellationTokenSource(Patience);
        try
        {
            while (true)
            {
                var packet = await this._channel.Reader.ReadAsync(cts.Token).ConfigureAwait(false);
                if (GetCode(packet).StartsWith(code, StringComparison.Ordinal))
                {
                    return packet;
                }

                skipped.Add(GetCode(packet));
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"There was no packet {code}, only: {string.Join(' ', skipped)}. Connected: {this.Connection.Connected}");
        }
    }

    /// <summary>Logs in.</summary>
    /// <param name="name">The name, which is also the password.</param>
    /// <returns>The answer.</returns>
    public async Task<byte> LogInAsync(string name)
    {
        var text = new byte[20];
        Encoding.ASCII.GetBytes(name, text);
        new Xor3Encryptor().Encrypt(text.AsSpan(0, 10));
        var password = new byte[20];
        Encoding.ASCII.GetBytes(name, password);
        new Xor3Encryptor().Encrypt(password);
        await this.Connection.SendLoginLongPasswordAsync(text.AsMemory(0, 10), password, 1, this._version, TestContent.Serial).ConfigureAwait(false);
        return (await this.WaitForAsync("F101").ConfigureAwait(false))[4];
    }

    /// <summary>Asks for the characters.</summary>
    /// <returns>The packet.</returns>
    public async Task<byte[]> GetCharactersAsync()
    {
        await this.Connection.SendRequestCharacterListAsync(0).ConfigureAwait(false);
        return await this.WaitForAsync("F300").ConfigureAwait(false);
    }

    /// <summary>Enters the game with a character.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The first packet with the state of the character.</returns>
    public async Task<byte[]> EnterAsync(string name)
    {
        await this.Connection.SendSelectCharacterAsync(name).ConfigureAwait(false);
        var result = await this.WaitForAsync("F303").ConfigureAwait(false);
        await this.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        return result;
    }

    /// <summary>Tells the server that the client is still there, as a real one does it.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PingAsync()
    {
        if (DateTime.UtcNow - this._lastPing > TimeSpan.FromSeconds(5))
        {
            this._lastPing = DateTime.UtcNow;
            await this.Connection.SendPingAsync((uint)Environment.TickCount, 20, 20).ConfigureAwait(false);
        }
    }

    /// <summary>Sends a packet as it is.</summary>
    /// <param name="packet">The packet.</param>
    /// <returns>The task.</returns>
    public ValueTask SendAsync(byte[] packet) => this.Connection.SendAsync(() =>
    {
        packet.CopyTo(this.Connection.Output.GetSpan(packet.Length));
        return packet.Length;
    });

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await this.Connection.DisconnectAsync().ConfigureAwait(false);
        this.Connection.Dispose();
    }

    private static string GetCode(byte[] packet)
    {
        var start = packet[0] is 0xC2 or 0xC4 ? 3 : 2;
        return Convert.ToHexString(packet.AsSpan(start, Math.Min(2, packet.Length - start)));
    }
}
