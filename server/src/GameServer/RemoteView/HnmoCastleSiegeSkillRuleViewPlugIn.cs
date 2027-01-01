// <copyright file="HnmoCastleSiegeSkillRuleViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Sends <c>F5 87</c> (1 byte: <c>0</c> or <c>1</c>) to notify clients whether the host allows
/// Castle Siege skills (44, 45, 46, 57, 73, 74, 269) on ordinary maps.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCastleSiegeSkillRuleViewPlugIn_Name), Description = nameof(PlugInResources.HnmoCastleSiegeSkillRuleViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9D3E7A15-4B2C-4F88-8C61-5E2A9B7D4F10")]
[MinimumClient(0, 0, ClientLanguage.Invariant)]
public sealed class HnmoCastleSiegeSkillRuleViewPlugIn : IHnmoCastleSiegeSkillRuleViewPlugIn
{
    /// <summary>Server-to-client subcode (<c>F5 87</c>).</summary>
    public const byte SubCode = 0x87;

    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="HnmoCastleSiegeSkillRuleViewPlugIn"/> class.
    /// </summary>
    /// <param name="player">The remote player.</param>
    public HnmoCastleSiegeSkillRuleViewPlugIn(RemotePlayer player) => this._player = player;

    /// <summary>Builds the exact 5-byte <c>C1 05 F5 87 [0|1]</c> frame (web client reads C1 05 F5 87 x; desktop accepts both).</summary>
    public static byte[] BuildFrame(bool allowedOnOrdinaryMaps)
        => [0xC1, 0x05, 0xF5, SubCode, allowedOnOrdinaryMaps ? (byte)1 : (byte)0];

    /// <inheritdoc />
    public async ValueTask ShowCastleSiegeSkillRuleAsync(bool allowedOnOrdinaryMaps)
    {
        if (this._player.Connection is not { Connected: true } connection)
        {
            return;
        }

        var frame = BuildFrame(allowedOnOrdinaryMaps);
        try
        {
            using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
            {
                await connection.Output.WriteAsync(frame).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore disconnected sockets.
        }
    }
}
