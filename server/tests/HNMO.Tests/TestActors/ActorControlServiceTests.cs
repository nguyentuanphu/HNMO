// <copyright file="ActorControlServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.TestActors;

using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.TestActors;
using HNMO.PlugIns;
using HNMO.Startup.TestActors;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Tests who may use the control endpoint of the test actors.</summary>
[TestFixture]
public class ActorControlServiceTests
{
    private const string Token = "0123456789abcdef" + "0123456789abcdef";

    /// <summary>The endpoint needs a port and a token, and only opens on this computer.</summary>
    /// <param name="port">The port.</param>
    /// <param name="address">The address.</param>
    /// <param name="token">The token.</param>
    /// <param name="expected">The endpoint, or <c>null</c> when it stays off.</param>
    [TestCase("55999", null, Token, "127.0.0.1:55999")]
    [TestCase("55999", "::1", Token, "[::1]:55999")]
    [TestCase("55999", null, null, null)]
    [TestCase("55999", null, "short", null)]
    [TestCase("55999", "0.0.0.0", Token, null)]
    [TestCase("55999", "192.0.2.1", Token, null)]
    [TestCase("55999", "no address", Token, null)]
    [TestCase("0", null, Token, null)]
    [TestCase(null, null, Token, null)]
    public void OpensOnlyOnThisComputerAndWithAToken(string? port, string? address, string? token, string? expected)
        => Assert.That(ActorEndpointOptions.TryParse(port, address, token)?.EndPoint.ToString(), Is.EqualTo(expected));

    /// <summary>Commands are only answered after the right token.</summary>
    /// <param name="firstLine">The first line of the client.</param>
    /// <param name="accepted">Whether the ping behind it is answered.</param>
    /// <returns>The task.</returns>
    [TestCase(Token, true)]
    [TestCase("0123456789abcdef" + "0123456789abcdeX", false)]
    [TestCase("""{"id":"1","cmd":"ping"}""", false)]
    public async Task AnswersOnlyAfterTheTokenAsync(string firstLine, bool accepted)
    {
        var registry = new Mock<IActorRegistry>();
        registry.Setup(r => r.StopAllAsync()).Returns(ValueTask.FromResult(0));
        registry.Setup(r => r.ListAsync()).Returns(ValueTask.FromResult<IReadOnlyList<ScriptedPlayer>>([]));
        var locator = new Mock<IGameServerContextLocator>();
        locator.Setup(l => l.Contexts).Returns([]);
        var handler = new ActorProtocolHandler(registry.Object, new BotsController(locator.Object, new NullLogger<BotsController>()));
        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }

        using var service = new ActorControlService(
            new ActorEndpointOptions(new IPEndPoint(IPAddress.Loopback, port), Token),
            registry.Object,
            handler,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null),
            NullLogger<ActorControlService>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await service.StartAsync(timeout.Token).ConfigureAwait(false);
        try
        {
            using var client = new TcpClient();
            while (!client.Connected)
            {
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
                }
                catch (SocketException)
                {
                    await Task.Delay(50, timeout.Token).ConfigureAwait(false);
                }
            }

            using var reader = new StreamReader(client.GetStream());
            await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\n" };
            await writer.WriteAsync(firstLine + "\n" + """{"id":"7","cmd":"ping"}""" + "\n").ConfigureAwait(false);
            var answer = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);

            Assert.That(answer, accepted ? Does.Contain("\"id\":\"7\"").And.Contain("\"ok\":true") : Does.Contain("\"ok\":false").And.Not.Contain("\"id\""));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }
}
