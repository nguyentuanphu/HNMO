// <copyright file="MapPresence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Runtime.CompilerServices;
using System.Threading;

/// <summary>
/// What belongs to an object independent of the map where it is.
/// </summary>
/// <remarks>
/// The queues belong to a single object, so that nobody waits for something which happens to another one.
/// </remarks>
internal sealed class MapPresence
{
    private static readonly ConditionalWeakTable<object, MapPresence> All = [];

    /// <summary>Gets the lock for coming to a map and leaving it.</summary>
    public Lock Gate { get; } = new();

    /// <summary>Gets or sets the map where the object is. It's only changed under the <see cref="Gate"/>.
    /// Whoever reads it without the gate has to expect that it changes at once.</summary>
    public GameMap? Map { get; set; }

    /// <summary>Gets the queue for everything which is shown to the object, if it's an observer.</summary>
    public WorkQueue Views { get; } = new();

    /// <summary>Gets the queue for changes of the list of those who observe the object.</summary>
    public WorkQueue Links { get; } = new();

    /// <summary>Gets the queue for telling plug-ins that the object came to a map or left it.</summary>
    public WorkQueue Events { get; } = new();

    /// <summary>Gets the presence of an object.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The presence. It's always the same for the same object.</returns>
    public static MapPresence Of(object obj) => All.GetOrCreateValue(obj);
}
