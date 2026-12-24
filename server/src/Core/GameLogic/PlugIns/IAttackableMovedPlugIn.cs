// <copyright file="IAttackableMovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when somebody is at another place.</summary>
[Guid("ABD191BC-AEA2-4308-8EAA-CAF0A0D6B46B")]
[PlugInPoint("Attackable moved", "Is called when a player is at another place or on another map.")]
public interface IAttackableMovedPlugIn
{
    /// <summary>Is called after a step, a warp or a change of the map.</summary>
    /// <param name="attackable">Who moved.</param>
    /// <returns>The task. Nobody waits for it, but its beginning runs under the lock of the player, so it must not wait there.</returns>
    /// <remarks>Unconfirmed: the name and the parameter, and that it's only called for players.</remarks>
    ValueTask AttackableMovedAsync(IAttackable attackable);
}
