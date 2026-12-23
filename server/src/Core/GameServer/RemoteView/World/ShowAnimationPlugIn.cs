// <copyright file="ShowAnimationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>
/// Shows how somebody moves without walking.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("D89CBF82-5AC1-423B-A478-F792136FCE3C")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class ShowAnimationPlugIn(RemotePlayer player) : ShowAnimationPlugInBase(player, 120);
