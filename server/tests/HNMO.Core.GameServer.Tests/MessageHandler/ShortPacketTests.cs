// <copyright file="ShortPacketTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.RemoteView;

/// <summary>Tests what happens when a packet ends too early.</summary>
[TestFixture]
internal class ShortPacketTests : HandlerTestBase
{
    /// <summary>No handler reads behind the end of a packet, however short it is.</summary>
    /// <param name="handler">The handler.</param>
    [TestCaseSource(nameof(Handlers))]
    public async Task ShortPacketAsync(Type handler)
    {
        var client = handler.GetCustomAttribute<MinimumClientAttribute>()?.Client;
        await this.EnterAsync(client is { Season: > 6 } newest ? newest : SeasonSix).ConfigureAwait(false);
        for (var length = handler.IsAssignableTo(typeof(ISubPacketHandlerPlugIn)) ? 4 : 3; length < 24; length++)
        {
            var packet = new byte[length];
            Array.Fill(packet, (byte)1);
            (packet[0], packet[1]) = (0xC1, (byte)length);
            var instance = (PlayerPacketHandler)Activator.CreateInstance(handler)!;
            Assert.That(async () => await instance.HandlePacketAsync(this.Player, packet).ConfigureAwait(false), Throws.Nothing, $"{length} bytes");
        }

        this.Problems.Clear();
    }

    private static IEnumerable<TestCaseData> Handlers()
        => typeof(RemotePlayer).Assembly.GetTypes()
            .Where(x => !x.IsAbstract && x.IsAssignableTo(typeof(PlayerPacketHandler)) && x.GetConstructor([]) is not null)
            .Select(x => new TestCaseData(x).SetArgDisplayNames(x.Name));
}
