// <copyright file="IItemSerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views;
using HNMO.Persistence;

/// <summary>Writes items in the way in which the client reads them.</summary>
public interface IItemSerializer : IViewPlugIn
{
    /// <summary>Gets the most bytes which an item needs.</summary>
    int NeededSpace { get; }

    /// <summary>Writes an item.</summary>
    /// <param name="target">Where it's written.</param>
    /// <param name="item">The item.</param>
    /// <returns>The number of written bytes.</returns>
    int SerializeItem(Span<byte> target, Item item);

    /// <summary>Makes an item from its bytes.</summary>
    /// <param name="source">The bytes.</param>
    /// <param name="gameConfiguration">The configuration with the definitions of the items.</param>
    /// <param name="persistenceContext">Where the item is made.</param>
    /// <returns>The item.</returns>
    Item DeserializeItem(Span<byte> source, GameConfiguration gameConfiguration, IContext persistenceContext);
}
