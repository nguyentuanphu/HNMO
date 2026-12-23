// <copyright file="IWhisperMessageReceivedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before a player sees a whispered message.</summary>
[Guid("A4BA9FA4-AEDA-49D2-800C-139639C3D901")]
[PlugInPoint("Whisper message received", "Is called before another player sees a whispered message, which can be prevented.")]
public interface IWhisperMessageReceivedPlugIn
{
    /// <summary>Is called before it happens. To prevent it, set <see cref="System.ComponentModel.CancelEventArgs.Cancel"/>, and tell the player why.</summary>
    /// <param name="args">The details.</param>
    /// <returns>The task.</returns>
    ValueTask WhisperMessageReceivedAsync(WhisperMessageReceivedArgs args);
}
