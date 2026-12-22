// <copyright file="ILogoutPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Login;

/// <summary>
/// Shows that the player leaves the game.
/// </summary>
public interface ILogoutPlugIn : IViewPlugIn
{
    /// <summary>Shows the way of leaving.</summary>
    /// <param name="logoutType">The way of leaving.</param>
    /// <returns>The task.</returns>
    ValueTask LogoutAsync(LogoutType logoutType);
}
