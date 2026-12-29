// <copyright file="Batch7MuunPentagramHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Text;
using System.Text.Json;
using HNMO.GameServer.MessageHandler.Originals;

/// <summary>Verifies F5:2B (Muun) and F5:5B (Pentagram) emit safe disabled snapshots to entered-world players.</summary>
[TestFixture]
internal class Batch7MuunPentagramHandlerTests : HandlerTestBase
{
    /// <summary>Valid entered-world F5:2B and F5:5B requests receive <c>enabled: false</c> and empty arrays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MuunAndPentagramHandlersReturnSafeDisabledSnapshotsAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);

        var muunPackets = await this.SendAsync("C1 F5 2B 00 00 00").ConfigureAwait(false);
        Assert.That(muunPackets, Has.Count.EqualTo(1));
        Assert.That((muunPackets[0][3], muunPackets[0][4]), Is.EqualTo(((byte)0xF5, (byte)0x2C)));
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(muunPackets[0][5..]).TrimEnd('\0')))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(0));
            Assert.That(doc.RootElement.GetProperty("inventory").GetArrayLength(), Is.EqualTo(0));
        }

        var pentagramPackets = await this.SendAsync("C1 F5 5B 00 00 00 00 00 00 00 00").ConfigureAwait(false);
        Assert.That(pentagramPackets, Has.Count.EqualTo(1));
        Assert.That((pentagramPackets[0][3], pentagramPackets[0][4]), Is.EqualTo(((byte)0xF5, (byte)0x5C)));
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(pentagramPackets[0][5..]).TrimEnd('\0')))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("pentagrams").GetArrayLength(), Is.EqualTo(0));
            Assert.That(doc.RootElement.GetProperty("errtels").GetArrayLength(), Is.EqualTo(0));
        }
    }
}
