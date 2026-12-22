// <copyright file="IInitializeMessengerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

using HNMO.Interfaces;

/// <summary>
/// Shows friends and letters after entering the game.
/// </summary>
public interface IInitializeMessengerPlugIn : IViewPlugIn
{
    /// <summary>Shows them.</summary>
    /// <param name="data">The friends and letters.</param>
    /// <param name="maxLetters">The highest number of letters.</param>
    /// <returns>The task.</returns>
    ValueTask InitializeMessengerAsync(MessengerInitializationData data, int maxLetters);
}
