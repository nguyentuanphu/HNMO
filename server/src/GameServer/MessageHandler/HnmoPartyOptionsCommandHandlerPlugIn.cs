// <copyright file="HnmoPartyOptionsCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.PartyOptions;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for <see cref="HnmoPartyOptionsCommand"/> (<c>F5 44</c>).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoPartyOptionsCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoPartyOptionsCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4A7E2D81-5B90-4C63-9F14-6E2A8B7C3012")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal class HnmoPartyOptionsCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoPartyOptionsCommand.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 5)
        {
            // Shorter than the part which is always there. The rest may be missing, depending on the client.
            return;
        }

        if (player.SelectedCharacter is null)
        {
            return;
        }

        if (PartyOptionsPlugIn.Get(player.GameContext) is not { } plugIn)
        {
            await player.InvokeViewPlugInAsync<IHnmoPartyOptionsViewPlugIn>(p =>
                p.ShowPartyOptionsAsync("{\"v\":1,\"enabled\":false,\"allowPasswordJoin\":false,\"allowAutoSpotParty\":false,\"huntingSpots\":[],\"hasParty\":false,\"isLeader\":false,\"ads\":[]}", requested: true)).ConfigureAwait(false);
            return;
        }

        HnmoPartyOptionsCommand cmd = packet;
        var args = ParsePayload(cmd.Payload);
        switch (cmd.Action)
        {
            case 1:
                await plugIn.AdvertiseAsync(player, args.Spot, args.Password, args.MinLevel, args.MaxLevel).ConfigureAwait(false);
                break;
            case 2:
                await plugIn.HandlePartyPassCommandAsync(player, args.Password).ConfigureAwait(false);
                break;
            case 3:
                await plugIn.JoinLeaderPartyAsync(player, args.Leader, args.Password).ConfigureAwait(false);
                break;
            case 4:
                await plugIn.StopAdvertisingAsync(player).ConfigureAwait(false);
                break;
            default:
                await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Reads the payload of the command. Missing fields and fields of another type get their default value.
    /// </summary>
    /// <param name="json">The payload.</param>
    /// <returns>The values of the payload.</returns>
    internal static (string Password, string Spot, string Leader, int MinLevel, int MaxLevel) ParsePayload(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (string.Empty, string.Empty, string.Empty, 1, 0);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
            {
                return (string.Empty, string.Empty, string.Empty, 1, 0);
            }

            return (Text(r, "password"), Text(r, "spot"), Text(r, "leader"), Number(r, "minLevel", 1), Number(r, "maxLevel", 0));
        }
        catch (JsonException)
        {
            return (string.Empty, string.Empty, string.Empty, 1, 0);
        }
    }

    private static string Text(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static int Number(JsonElement root, string name, int defaultValue)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : defaultValue;
}
