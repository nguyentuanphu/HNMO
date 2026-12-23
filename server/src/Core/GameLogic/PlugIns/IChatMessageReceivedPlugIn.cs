// <copyright file="IChatMessageReceivedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before others see a message of a player, except for whispered ones.</summary>
[Guid("026BF30C-6602-444E-862C-FAE19308E5EA")]
[PlugInPoint("Chat message received", "Is called before others see a message, which can be prevented.")]
public interface IChatMessageReceivedPlugIn
{
    /// <summary>Is called before it happens. To prevent it, set <see cref="System.ComponentModel.CancelEventArgs.Cancel"/>, and tell the player why.</summary>
    /// <param name="args">The details.</param>
    /// <returns>The task.</returns>
    ValueTask ChatMessageReceivedAsync(ChatMessageReceivedArgs args);
}
