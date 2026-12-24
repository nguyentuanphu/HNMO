// <copyright file="NoViews.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.Core.PlugIns;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>The views of somebody without a client.</summary>
internal sealed class NoViews : ICustomPlugInContainer<IViewPlugIn>
{
    /// <summary>Gets the only instance.</summary>
    public static NoViews Instance { get; } = new();

    /// <inheritdoc />
    public T? GetPlugIn<T>()
        where T : class, IViewPlugIn => null;
}
