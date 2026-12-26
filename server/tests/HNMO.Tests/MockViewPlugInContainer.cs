// <copyright file="MockViewPlugInContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using Moq;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;

/// <summary>
/// A view plugin container which automatically create mocks for requested view plugins.
/// </summary>
/// <remarks>
/// The real container (<see cref="CustomPlugInContainerBase{TPlugIn}"/>) keeps its plugins in a
/// <see cref="ConcurrentDictionary{TKey,TValue}"/> and only ever reads from it here, so a player can
/// be asked for the same view plugin from several tasks at once. This one creates its mocks on
/// demand, so it has to be safe for that too - otherwise two threads requesting the same view plugin
/// for the first time both try to add it, and one of them fails.
/// </remarks>
public class MockViewPlugInContainer : ICustomPlugInContainer<IViewPlugIn>
{
    private readonly ConcurrentDictionary<Type, IViewPlugIn> _mocks = new();
    private readonly ConcurrentDictionary<Type, bool> _missing = new();

    /// <summary>
    /// The client of the player doesn't know this view, like an older one.
    /// </summary>
    /// <typeparam name="T">The type of the view plug-in.</typeparam>
    public void Remove<T>()
        where T : class, IViewPlugIn
    {
        this._missing[typeof(T)] = true;
    }

    /// <inheritdoc />
    public T GetPlugIn<T>()
        where T : class, IViewPlugIn
    {
        if (this._missing.ContainsKey(typeof(T)))
        {
            return null!;
        }

        return (T)this._mocks.GetOrAdd(typeof(T), _ => new Mock<T>().Object);
    }
}
