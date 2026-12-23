// <copyright file="IGuildCreatingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before a guild is founded.</summary>
[Guid("2D7F5B19-E863-4C21-8A4D-9F0C3E6B7D58")]
[PlugInPoint("Guild creating", "Is called before a guild is founded, which can be prevented.")]
public interface IGuildCreatingPlugIn
{
    /// <summary>Is called before it happens. To prevent it, set <see cref="System.ComponentModel.CancelEventArgs.Cancel"/>, and tell the player why.</summary>
    /// <param name="args">The details.</param>
    /// <returns>The task.</returns>
    ValueTask GuildCreatingAsync(GuildCreatingArgs args);
}
