// <copyright file="IShowGuildWarDeclaredPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows that a guild war begins.
/// </summary>
public interface IShowGuildWarDeclaredPlugIn : IViewPlugIn
{
    /// <summary>Shows the war.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowDeclaredAsync();
}
