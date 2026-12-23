// <copyright file="LocalPortProbeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Sockets;
using NUnit.Framework;

/// <summary>Asking whether a port is open must never take that port away from the program which is about to open it.</summary>
[TestFixture]
public class LocalPortProbeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    [Test]
    public async Task AListeningPortIsOpenAndAFreeOneIsNotAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Assert.That(await LocalPortProbe.IsOpenAsync("127.0.0.1", port, Timeout, CancellationToken.None).ConfigureAwait(false), Is.True);
        listener.Stop();
        Assert.That(await LocalPortProbe.IsOpenAsync("127.0.0.1", port, Timeout, CancellationToken.None).ConfigureAwait(false), Is.False);
    }

    /// <summary>A connection which reached itself counts as closed, and a game server can open the port right afterwards.</summary>
    [Test]
    [Platform("Linux")]
    public void AConnectionToItselfIsResetAndLeavesThePortFree()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)socket.LocalEndPoint!).Port;
        socket.Connect(IPAddress.Loopback, port);
        Assert.That(socket.Connected, Is.True, "the connection reached itself");

        Assert.That(HNMO.Network.SelfConnection.Reset(socket), Is.True);
        using var server = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        Assert.DoesNotThrow(() => server.Bind(new IPEndPoint(IPAddress.Any, port)));
        Assert.DoesNotThrow(() => server.Listen());
    }

    /// <summary>A connection the other side has closed was no connection to itself, and asking doesn't throw.</summary>
    [Test]
    public void AClosedConnectionIsNoConnectionToItself()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Assert.That(HNMO.Network.SelfConnection.Reset(socket), Is.False);
        socket.Dispose();
        Assert.That(HNMO.Network.SelfConnection.Reset(socket), Is.False);
    }

    /// <summary>Asks a closed port so often that the system picks the same port for the connection several times.</summary>
    [Test]
    [Explicit("Takes about a minute.")]
    [Platform("Linux")]
    public async Task AClosedPortNeverLooksOpenAsync()
    {
        var hits = 0;
        for (var i = 0; i < 200_000; i++)
        {
            hits += await LocalPortProbe.IsOpenAsync("127.0.0.1", 44406, Timeout, CancellationToken.None).ConfigureAwait(false) ? 1 : 0;
        }

        Assert.That(hits, Is.Zero);
    }
}
