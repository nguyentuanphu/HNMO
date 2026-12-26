// <copyright file="ShowAnimationPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;

/// <summary>
/// Shows old clients how somebody moves without walking.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowAnimationPlugIn075_Name), Description = nameof(PlugInResources.ShowAnimationPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("AF89AC54-B902-490E-987F-3ED87145A884")]
[MaximumClient(0, 89, ClientLanguage.Invariant)]
public class ShowAnimationPlugIn075(RemotePlayer player) : ShowAnimationPlugInBase(player, 100);
