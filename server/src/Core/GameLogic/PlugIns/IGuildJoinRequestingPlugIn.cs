// <copyright file="IGuildJoinRequestingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before a player asks to join a guild.</summary>
[Guid("8E4A1D63-2C95-4B07-A3F8-6D2B9E5C1A70")]
[PlugInPoint("Guild join requesting", "Is called before a player asks to join a guild, which can be prevented.")]
public interface IGuildJoinRequestingPlugIn
{
    /// <summary>Is called before it happens. To prevent it, set <see cref="System.ComponentModel.CancelEventArgs.Cancel"/>, and tell the player why.</summary>
    /// <param name="args">The details.</param>
    /// <returns>The task.</returns>
    ValueTask GuildJoinRequestingAsync(GuildJoinRequestingArgs args);
}
