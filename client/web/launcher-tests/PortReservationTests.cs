// <copyright file="PortReservationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Sockets;
using NUnit.Framework;

/// <summary>Tests that HNMO's ports aren't given to outgoing connections.</summary>
[TestFixture]
[Platform("Linux")]
public class PortReservationTests
{
    private const int First = 33100;
    private const int Count = 60;
    private static readonly (int First, int Last) All = (1, 65535);

    /// <summary>All ports for players and the database are held, of every season.</summary>
    [Test]
    public void ThePortsOfAllSeasonsAreHeld()
    {
        var ports = PortReservation.PortsOf(44406, 55432);
        Assert.That(ports, Is.SupersetOf(new[] { 44405, 44406, 44506, 44606, 44706, 45901, 45906, 46001, 46106, 46201, 45980, 46080, 46180, 46280, 55432 }));
        Assert.That(PortReservation.InRange(ports, (45000, 46000)), Is.EquivalentTo(new[] { 45901, 45902, 45903, 45904, 45905, 45906, 45980 }));
    }

    /// <summary>
    /// Connections may only use a small range of which every second port is held: they get the other ones, and a server
    /// still opens a held port, also a second time. Without the reservation they take these ports as well.
    /// </summary>
    [Test]
    public void AConnectionNeverGetsAHeldPortButAServerDoes()
    {
        var wanted = Enumerable.Range(First, Count).Where(p => p % 2 == 0).ToList();
        Assert.That(UsedByConnections().Intersect(wanted), Is.Not.Empty, "Without the reservation.");

        using var reservation = PortReservation.Start(wanted, All);
        var held = reservation.Held;
        Assert.That(held, Has.Count.GreaterThan(Count / 4));
        Assert.That(UsedByConnections().Intersect(held), Is.Empty);

        foreach (var address in new[] { IPAddress.Any, IPAddress.Any, IPAddress.Loopback })
        {
            Assert.That(CanConnect(held.First()), Is.False, "Nobody listens there.");
            using var server = new TcpListener(address, held.First());
            server.Start();
            Assert.That(CanConnect(held.First()), Is.True);
        }
    }

    /// <summary>A port which is in use at first is held as soon as it's free.</summary>
    [Test]
    public void APortInUseIsHeldLater()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        using var reservation = PortReservation.Start([port], All);
        Assert.That(reservation.Held, Is.Empty);
        server.Stop();
        Assert.That(() => reservation.Held, Is.EqualTo(new[] { port }).After(5000, 100));
    }

    /// <summary>
    /// A host can change the ports of a season: they're held once the season told them, and from the first moment of the next
    /// start. A season which has no port yet doesn't take that away, and a broken file does no harm.
    /// </summary>
    [Test]
    public void ChangedPortsAreHeldAtTheNextStart()
    {
        // Below the ports which Linux gives to outgoing connections (from 32768): one of another program could have them.
        var file = Path.Combine(TestContext.CurrentContext.WorkDirectory, Path.GetRandomFileName());
        try
        {
            using (var first = PortReservation.Start([], (23000, 23999), file))
            {
                first.SetSeason("arena", [23201, 23202, 80]);
                first.SetSeason("arena", []);
                Assert.That(first.Held, Is.EquivalentTo(new[] { 23201, 23202 }));
            }

            using (var second = PortReservation.Start([23203], (23000, 23999), file))
            {
                Assert.That(second.Held, Is.EquivalentTo(new[] { 23201, 23202, 23203 }));
            }

            File.WriteAllText(file, "{ broken");
            using var third = PortReservation.Start([23203], (23000, 23999), file);
            Assert.That(third.Held, Is.EqualTo(new[] { 23203 }));
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static bool CanConnect(int port)
    {
        try
        {
            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    // Opens connections until no port of the range is left.
    private static HashSet<int> UsedByConnections()
    {
        const int ipProtocol = 0;
        const int localPortRange = 51;
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start(Count * 2);
        var open = new List<Socket>();
        try
        {
            while (open.Count <= Count)
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                open.Add(socket);
                try
                {
                    socket.SetRawSocketOption(ipProtocol, localPortRange, BitConverter.GetBytes(((uint)(First + Count - 1) << 16) | First));
                }
                catch (SocketException)
                {
                    Assert.Ignore("This Linux is too old to limit the ports of one connection.");
                }

                try
                {
                    socket.Connect(server.LocalEndpoint);
                }
                catch (SocketException)
                {
                    break;
                }
            }

            return [.. open.Where(s => s.Connected).Select(s => ((IPEndPoint)s.LocalEndPoint!).Port)];
        }
        finally
        {
            // Reset them: the ports are free at once.
            open.ForEach(s => s.Close(0));
        }
    }
}
