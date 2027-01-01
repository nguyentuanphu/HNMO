// <copyright file="HnmoPartyVoiceSignalHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using System.Text;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.PartyVoice;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handles <c>C2 0xF5 0x82</c>: relays validated WebRTC party voice signaling JSON
/// to current party members on the same game server as <c>C2 0xF5 0x83</c>.
/// Never trusts client-supplied <c>from</c>, never logs SDP/ICE content,
/// and drops rate-limit state when a player leaves or disconnects.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoPartyVoiceSignalHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoPartyVoiceSignalHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8B3A2C74-6D15-4F9E-A82C-1E5D94B72035")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoPartyVoiceSignalHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client -&gt; Server subcode (<c>0x82</c>).</summary>
    public const byte RequestSubCode = PartyVoiceHostSettings.ClientSignalSubCode;

    /// <summary>Server -&gt; Client subcode (<c>0x83</c>).</summary>
    public const byte ResponseSubCode = PartyVoiceHostSettings.ServerSignalSubCode;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => RequestSubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is not { } hero)
        {
            return;
        }

        // Expect C2 lenHi lenLo F5 82 <utf8-json> [optional null terminator]
        if (packet.Length <= 5 || packet.Span[0] != 0xC2 || packet.Span[3] != ChatCommandGroupHandlerPlugIn.GroupKey || packet.Span[4] != RequestSubCode)
        {
            return;
        }

        var payload = packet.Span[5..];
        if (payload.Length > 0 && payload[^1] == 0)
        {
            payload = payload[..^1];
        }

        if (payload.Length == 0 || payload.Length > PartyVoiceHostSettings.MaxSignalBytes)
        {
            return;
        }

        var rawJson = Encoding.UTF8.GetString(payload);
        var nowMs = Environment.TickCount64;
        var liveSettings = PartyVoiceServerRelay.GetLiveSettings(nowMs);

        // Allow clients to ask for the current host switch & STUN list even when disabled or solo (rate-limited).
        if (rawJson.Contains("\"config-request\"", StringComparison.Ordinal))
        {
            if (!PartyVoiceServerRelay.Shared.TryAllowConfigRequest(hero.Name, nowMs))
            {
                return;
            }

            await SendJsonAsync(player, PartyVoiceServerRelay.BuildConfigJson(liveSettings)).ConfigureAwait(false);
            return;
        }

        if (player.Party is not { } party || !liveSettings.Enabled)
        {
            return;
        }

        var members = party.PartyList;
        var memberNames = new List<string>(members.Count);
        foreach (var member in members)
        {
            memberNames.Add(member.Name);
        }

        var forward = PartyVoiceServerRelay.Shared.TryValidateAndRewrite(
            hero.Name,
            liveSettings.Enabled,
            memberNames,
            rawJson,
            nowMs);
        if (forward is null)
        {
            return;
        }

        if (forward.RewrittenJson.Contains("\"kind\":\"leave\"", StringComparison.Ordinal))
        {
            PartyVoiceServerRelay.Shared.OnMemberLeft(hero.Name);
        }

        var recipientSet = new HashSet<string>(forward.Recipients, StringComparer.Ordinal);
        foreach (var member in members)
        {
            if (member is not RemotePlayer remote || !recipientSet.Contains(remote.Name))
            {
                continue;
            }

            await SendJsonAsync(remote, forward.RewrittenJson).ConfigureAwait(false);
        }
    }

    internal static async ValueTask SendJsonAsync(Player target, string json)
    {
        if (target is not RemotePlayer remote || remote.Connection is not { Connected: true } connection)
        {
            return;
        }

        var jsonByteCount = Encoding.UTF8.GetByteCount(json);
        var totalLength = 5 + jsonByteCount + 1;
        if (totalLength > ushort.MaxValue)
        {
            return;
        }

        int Write()
        {
            var span = connection.Output.GetSpan(totalLength)[..totalLength];
            span[0] = 0xC2;
            span[1] = (byte)(totalLength >> 8);
            span[2] = (byte)(totalLength & 0xFF);
            span[3] = ChatCommandGroupHandlerPlugIn.GroupKey;
            span[4] = ResponseSubCode;
            Encoding.UTF8.GetBytes(json, span[5..^1]);
            span[^1] = 0;
            return totalLength;
        }

        await connection.SendAsync(Write).ConfigureAwait(false);
    }
}
