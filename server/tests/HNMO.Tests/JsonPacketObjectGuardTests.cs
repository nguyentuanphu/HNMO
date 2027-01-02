// <copyright file="JsonPacketObjectGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text;
using HNMO.GameLogic;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.Interfaces;

/// <summary>
/// Regression test ensuring every JSON-reading <c>GameServer/MessageHandler</c> guards
/// <c>RootElement.ValueKind == JsonValueKind.Object</c> and never throws on non-object JSON
/// (numbers, arrays, strings, booleans, null).
/// </summary>
[TestFixture]
public sealed class JsonPacketObjectGuardTests
{
    private static readonly string[] NonObjectJsonSamples = ["123", "[]", "\"text\"", "true", "null"];

    /// <summary>Feeds non-object JSON to every JSON-parsing MessageHandler plugin.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task AllJsonMessageHandlers_IgnoreNonObjectJsonWithoutThrowingAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handlers = new (ISubPacketHandlerPlugIn Handler, bool IncludeActionByte)[]
        {
            (new HnmoInspectPrivacyHandlerPlugIn(), false),
            (new HnmoInspectHandlerPlugIn(), false),
            (new HnmoEventInventoryHandlerPlugIn(), false),
            (new HnmoNpcBuyBackHandlerPlugIn(), false),
            (new HnmoBugReportCommandHandlerPlugIn(), true),
            (new HnmoPartyOptionsCommandHandlerPlugIn(), true),
        };

        foreach (var (handler, includeActionByte) in handlers)
        {
            foreach (var sample in NonObjectJsonSamples)
            {
                var packet = BuildC2F5Packet((byte)handler.Key, sample, includeActionByte);
                Assert.DoesNotThrowAsync(
                    async () => await handler.HandlePacketAsync(player, packet).ConfigureAwait(false),
                    $"{handler.GetType().Name} threw for JSON payload: {sample}");
            }
        }
    }

    private static byte[] BuildC2F5Packet(byte subCode, string json, bool includeActionByte)
    {
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var headerLen = includeActionByte ? 6 : 5;
        var totalLen = headerLen + jsonBytes.Length;
        var packet = new byte[totalLen];
        packet[0] = 0xC2;
        packet[1] = (byte)(totalLen >> 8);
        packet[2] = (byte)(totalLen & 0xFF);
        packet[3] = 0xF5;
        packet[4] = subCode;
        if (includeActionByte)
        {
            packet[5] = 1;
        }

        Buffer.BlockCopy(jsonBytes, 0, packet, headerLen, jsonBytes.Length);
        return packet;
    }
}
