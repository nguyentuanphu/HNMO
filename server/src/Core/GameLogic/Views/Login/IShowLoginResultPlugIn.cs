// <copyright file="IShowLoginResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Login;

/// <summary>
/// Shows the result of the login.
/// </summary>
public interface IShowLoginResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="loginResult">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowLoginResultAsync(LoginResult loginResult);
}
