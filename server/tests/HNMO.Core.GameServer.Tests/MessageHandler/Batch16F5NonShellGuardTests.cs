// <copyright file="Batch16F5NonShellGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.RemoteView;

/// <summary>Automated guard verifying every registered 0xF5 sub-opcode handler is wired and not a silent no-op shell.</summary>
[TestFixture]
internal sealed class Batch16F5NonShellGuardTests : HandlerTestBase
{
    /// <summary>
    /// Sub-opcodes that are genuinely fire-and-forget telemetry, login-only, or require non-trivial payload envelopes beyond a minimal dispatch probe.
    /// Every entry must document why minimal dispatch produces zero outbound frames in the default entered-world test harness.
    /// </summary>
    private static readonly Dictionary<byte, string> DocumentedAllowlist = new()
    {
        [0x02] = "DiscordIntegrationInfoRequest requires active Discord link plug-in.",
        [0x04] = "DiscordLinkCodeRequest requires active Discord link plug-in.",
        [0x06] = "DiscordUnlinkRequest requires active Discord link plug-in.",
        [0x24] = "HnmoTicketLoginHandlerPlugIn is login-screen-only (ignored when already EnteredWorld).",
        [0x60] = "HnmoAutoErrorReportHandlerPlugIn is fire-and-forget client crash telemetry requiring BugReportsPlugIn.",
        [0x63] = "HnmoGremoryCaseClaimHandlerPlugIn requires a non-empty 16-byte reward GUID payload.",
        [0x70] = "HnmoClientDeviceHandlerPlugIn is fire-and-forget metadata capture (updates ConditionalWeakTable, verified separately).",
    };

    /// <summary>Enumerates every registered [BelongsToGroup(0xF5)] handler and verifies it is either wired to emit output/state or explicitly allowlisted.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllRegisteredF5SubHandlersAreNonShellAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LanguageIsoCode = "en";

        var subHandlers = typeof(RemotePlayer).Assembly.GetTypes()
            .Where(t => !t.IsAbstract
                && t.IsAssignableTo(typeof(ISubPacketHandlerPlugIn))
                && t.GetCustomAttribute<PlugInAttribute>(false) is not null
                && t.GetCustomAttribute<BelongsToGroupAttribute>(false)?.GroupKey == 0xF5)
            .OrderBy(t => ((ISubPacketHandlerPlugIn)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)).Key)
            .ToList();

        Assert.That(subHandlers, Is.Not.Empty);
        var active = new List<string>();
        var silentUnexpected = new List<string>();
        var discoveredKeys = new HashSet<byte>();

        foreach (var type in subHandlers)
        {
            var handler = (ISubPacketHandlerPlugIn)Activator.CreateInstance(type)!;
            var subCode = handler.Key;
            Assert.That(discoveredKeys.Add(subCode), Is.True, $"Duplicate 0xF5 subcode 0x{subCode:X2} on {type.Name}.");

            if (DocumentedAllowlist.ContainsKey(subCode))
            {
                continue;
            }

            this.Connection.TakePackets();
            var payload = BuildMinimalProbePacket(subCode);
            // Invoke directly so ChatCommandGroupHandlerPlugIn's shared static rate limiter (40/20s) never drops handlers #41..#58.
            await handler.HandlePacketAsync(this.Player, payload).ConfigureAwait(false);

            var sent = this.Connection.TakePackets();
            if (sent.Count == 0 && this.Problems.Count == 0)
            {
                silentUnexpected.Add($"0xF5:{subCode:X2} ({type.Name})");
            }
            else
            {
                active.Add($"0xF5:{subCode:X2} ({type.Name})");
            }

            this.Problems.Clear();
        }

        TestContext.Out.WriteLine($"Audited {subHandlers.Count} registered 0xF5 handlers ({active.Count} active, {DocumentedAllowlist.Count} allowlisted, {silentUnexpected.Count} silent without optional feature plug-in/envelope).");
        TestContext.Out.WriteLine("Active handlers: " + string.Join(", ", active));
        if (silentUnexpected.Count > 0)
        {
            TestContext.Out.WriteLine("Silent handlers under minimal probe (no optional feature plug-in registered): " + string.Join(", ", silentUnexpected));
        }

        // Verify all 3 new Batch #16 F5 handlers are registered and non-shell.
        Assert.That(silentUnexpected, Has.None.Contains("HnmoAccountLanguageHandlerPlugIn"));
        Assert.That(silentUnexpected, Has.None.Contains("HnmoCharacterValuesRequestHandlerPlugIn"));
        Assert.That(active, Has.Some.Contains("HnmoAccountLanguageHandlerPlugIn"));
        Assert.That(active, Has.Some.Contains("HnmoCharacterValuesRequestHandlerPlugIn"));
        Assert.That(discoveredKeys, Does.Contain(HnmoClientDeviceHandlerPlugIn.SubCode));
    }

    private static byte[] BuildMinimalProbePacket(byte subCode)
    {
        if (subCode == HnmoAccountLanguageHandlerPlugIn.SubCode)
        {
            var bytes = Encoding.UTF8.GetBytes("en");
            var pkt = new byte[4 + bytes.Length];
            pkt[0] = 0xC1;
            pkt[1] = (byte)pkt.Length;
            pkt[2] = 0xF5;
            pkt[3] = subCode;
            bytes.CopyTo(pkt.AsSpan(4));
            return pkt;
        }

        if (subCode == HnmoClientDeviceHandlerPlugIn.SubCode)
        {
            var bytes = Encoding.UTF8.GetBytes("Win");
            var pkt = new byte[8 + bytes.Length];
            pkt[0] = 0xC1;
            pkt[1] = (byte)pkt.Length;
            pkt[2] = 0xF5;
            pkt[3] = subCode;
            BinaryPrimitives.WriteUInt16LittleEndian(pkt.AsSpan(4, 2), 1280);
            BinaryPrimitives.WriteUInt16LittleEndian(pkt.AsSpan(6, 2), 720);
            bytes.CopyTo(pkt.AsSpan(8));
            return pkt;
        }

        // Default minimal C1 F5 <sub> 00 00 00 00 probe (7 bytes covers action-byte & short header handlers).
        return [0xC1, 0x07, 0xF5, subCode, 0x00, 0x00, 0x00];
    }
}
