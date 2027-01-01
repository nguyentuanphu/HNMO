// <copyright file="CharacterSelectPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for character select packets (0xF3, 0x03 identifier).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterSelectPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterSelectPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("82638A51-6C8E-46DF-9B4D-BF976D49A4A6")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
internal class CharacterSelectPacketHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const double SelectCharacterTimeoutThresholdMs = 2000.0;
    private readonly SelectCharacterAction _characterSelectAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => 3;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        SelectCharacter message = packet;
        var started = Stopwatch.GetTimestamp();
        try
        {
            await this._characterSelectAction.SelectCharacterAsync(player, message.Name).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            ServerIncidentTelemetry.Default.ReportNetworkProtocol(
                "F3_03_SELECT_CHARACTER_TIMEOUT",
                $"SelectCharacter (f3 03) timed out: {ex.Message}",
                new Dictionary<string, string> { ["elapsedMs"] = Stopwatch.GetElapsedTime(started).TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) });
            throw;
        }

        var elapsed = Stopwatch.GetElapsedTime(started);
        if (elapsed.TotalMilliseconds > SelectCharacterTimeoutThresholdMs)
        {
            ServerIncidentTelemetry.Default.ReportNetworkProtocol(
                "F3_03_SELECT_CHARACTER_TIMEOUT",
                $"SelectCharacter (f3 03) exceeded {SelectCharacterTimeoutThresholdMs} ms threshold.",
                new Dictionary<string, string> { ["elapsedMs"] = elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) });
        }
    }
}