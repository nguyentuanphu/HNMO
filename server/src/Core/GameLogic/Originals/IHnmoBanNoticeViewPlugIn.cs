// <copyright file="IHnmoBanNoticeViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Login;

/// <summary>
/// A view which HNMO has added to the game. This is a stand-in until the original file is moved here.
/// </summary>
public interface IHnmoBanNoticeViewPlugIn : IViewPlugIn
{
    /// <summary>Shows: ban notice.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask SendBanNoticeAsync(string json);
}
