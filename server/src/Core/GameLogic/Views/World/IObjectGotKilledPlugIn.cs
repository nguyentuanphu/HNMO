// <copyright file="IObjectGotKilledPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows that somebody died.
/// </summary>
public interface IObjectGotKilledPlugIn : IViewPlugIn
{
    /// <summary>Shows a death.</summary>
    /// <param name="killedObject">Who died.</param>
    /// <param name="killerObject">Who killed them, or <c>null</c> if it wasn't anybody who can be on a map. For a pet it's its owner.</param>
    /// <returns>The task.</returns>
    ValueTask ObjectGotKilledAsync(IAttackable killedObject, IAttacker? killerObject);
}
