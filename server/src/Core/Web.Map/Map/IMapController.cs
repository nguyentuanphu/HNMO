// <copyright file="IMapController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

using HNMO.GameLogic;

/// <summary>Controls a live 3D/2D map viewer instance (§2.2, §4.1).</summary>
public interface IMapController : IAsyncDisposable
{
    /// <summary>Gets the observed players on the map.</summary>
    IReadOnlyCollection<Player> Players { get; }
}
