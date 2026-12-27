// <copyright file="CustomPlugInContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

using System.Collections.Concurrent;
using HNMO.Core.PlugIns;

/// <summary>In-memory <see cref="ICustomPlugInContainer{TPlugIn}"/> for map view plug-ins (§2.2).</summary>
/// <typeparam name="TPlugIn">The plug-in interface type.</typeparam>
public sealed class CustomPlugInContainer<TPlugIn> : ICustomPlugInContainer<TPlugIn>
    where TPlugIn : class
{
    private readonly ConcurrentDictionary<Type, TPlugIn> _plugIns = new();

    /// <inheritdoc />
    public T GetPlugIn<T>()
        where T : class, TPlugIn
    {
        if (this._plugIns.TryGetValue(typeof(T), out var plugIn) && plugIn is T typed)
        {
            return typed;
        }

        throw new KeyNotFoundException($"Plug-in '{typeof(T).FullName}' is not registered.");
    }

    /// <summary>Registers a plug-in instance for <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The plug-in interface type.</typeparam>
    /// <param name="plugIn">The plug-in instance.</param>
    public void RegisterPlugIn<T>(T plugIn)
        where T : class, TPlugIn
    {
        ArgumentNullException.ThrowIfNull(plugIn);
        this._plugIns[typeof(T)] = plugIn;
    }
}
