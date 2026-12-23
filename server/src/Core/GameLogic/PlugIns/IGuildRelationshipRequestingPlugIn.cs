// <copyright file="IGuildRelationshipRequestingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before a guild master asks another one to begin or end a relation of their guilds.</summary>
/// <remarks>Missing: the name and the parameters of this point aren't in the specification.</remarks>
[Guid("7D2C6A5F-91E4-4B38-8C0B-52F7A3E61D94")]
[PlugInPoint("Guild relationship requesting", "Is called before a guild master asks for an alliance or hostility, which can be prevented.")]
public interface IGuildRelationshipRequestingPlugIn
{
    /// <summary>Is called before it happens. To prevent it, set <see cref="System.ComponentModel.CancelEventArgs.Cancel"/>, and show the player why.</summary>
    /// <param name="args">The details.</param>
    /// <returns>The task.</returns>
    ValueTask GuildRelationshipRequestingAsync(GuildRelationshipRequestingArgs args);
}
