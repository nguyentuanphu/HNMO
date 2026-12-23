// <copyright file="IAttackableGotKilledPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when somebody was killed.</summary>
[Guid("E1B7C0D4-23F9-4B86-A1C5-7D9E60F2B834")]
[PlugInPoint("Attackable got killed", "Is called when a player was killed.")]
public interface IAttackableGotKilledPlugIn
{
    /// <summary>Is called once for each death, before the return.</summary>
    /// <param name="killed">Who was killed.</param>
    /// <param name="killer">Who caused it. For a pet it's its owner.</param>
    /// <returns>The task.</returns>
    ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer);
}
