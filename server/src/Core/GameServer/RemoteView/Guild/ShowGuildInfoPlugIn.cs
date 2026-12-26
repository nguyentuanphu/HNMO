// <copyright file="ShowGuildInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;

/// <summary>
/// Shows the name and the logo of a guild.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildInfoPlugIn_Name), Description = nameof(PlugInResources.ShowGuildInfoPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("65F9D310-4ADF-48B4-ACE2-16779B254ECF")]
public class ShowGuildInfoPlugIn(RemotePlayer player) : IShowGuildInfoPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildInfoAsync(uint guildId) => player.SendGuildInformationAsync(guildId);
}
