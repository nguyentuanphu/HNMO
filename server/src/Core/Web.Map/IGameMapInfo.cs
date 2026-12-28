// <copyright file="IGameMapInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map;

using System.ComponentModel;

/// <summary>Observable live map metadata for the Live Map viewer.</summary>
public interface IGameMapInfo : INotifyPropertyChanged
{
    /// <summary>Gets the map ID.</summary>
    Guid Id { get; }

    /// <summary>Gets the numeric map number.</summary>
    short MapNumber { get; }

    /// <summary>Gets the map display name.</summary>
    string MapName { get; }

    /// <summary>Gets the raw terrain data.</summary>
    byte[]? TerrainData { get; }

    /// <summary>Gets the players currently on this map.</summary>
    IList<IPlayerInfo> Players { get; }

    /// <summary>Gets the current player count.</summary>
    int PlayerCount { get; }
}
