// <copyright file="IHnmoStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Reads and updates persistent JSON feature state keyed by section inside a state file.</summary>
public interface IHnmoStateStore
{
    /// <summary>Reads the state section <paramref name="sectionKey"/> from <paramref name="fileName"/>.</summary>
    /// <typeparam name="T">The state type.</typeparam>
    /// <param name="fileName">The configured state file path (or empty for in-memory only).</param>
    /// <param name="sectionKey">The section key for the calling feature.</param>
    /// <returns>The deserialized state, or <c>null</c> if absent.</returns>
    T? Read<T>(string? fileName, string sectionKey)
        where T : class;

    /// <summary>Atomically updates the state section <paramref name="sectionKey"/> in <paramref name="fileName"/>.</summary>
    /// <typeparam name="T">The state type.</typeparam>
    /// <param name="fileName">The configured state file path (or empty for in-memory only).</param>
    /// <param name="sectionKey">The section key for the calling feature.</param>
    /// <param name="update">Produces the next state from the previous state (or <c>null</c>).</param>
    /// <returns>The updated state.</returns>
    T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
        where T : class;
}
