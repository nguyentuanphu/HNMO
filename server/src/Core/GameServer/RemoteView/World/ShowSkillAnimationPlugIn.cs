// <copyright file="ShowSkillAnimationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows skills which are used on somebody.
/// </summary>
/// <remarks>Unconfirmed: the mark for an effect in the number of the target, which is the one of the older packets.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowSkillAnimationPlugIn_Name), Description = nameof(PlugInResources.ShowSkillAnimationPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A25CC420-C848-4A87-81E5-B86C4241AF35")]
[MinimumClient(3, 0, ClientLanguage.Invariant)]
public class ShowSkillAnimationPlugIn(RemotePlayer player) : ShowSkillAnimationPlugInBase(player)
{
    private const ushort EffectMark = 0x8000;

    /// <inheritdoc />
    protected override ValueTask SendAsync(ushort skill, ushort attacker, ushort target, bool effectApplied)
        => this.Player.Connection.SendSkillAnimationAsync(skill, attacker, effectApplied ? (ushort)(target | EffectMark) : target);
}
