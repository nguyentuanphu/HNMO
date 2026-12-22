// <copyright file="IShowLoginWindowPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Login;

/// <summary>
/// Shows that the player can log in.
/// </summary>
public interface IShowLoginWindowPlugIn : IViewPlugIn
{
    /// <summary>Shows the login window.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowLoginWindowAsync();
}
