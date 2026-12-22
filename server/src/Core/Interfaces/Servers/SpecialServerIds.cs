// <copyright file="SpecialServerIds.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The identifiers of servers which aren't game servers. Smaller values belong to game servers.</summary>
public static class SpecialServerIds
{
    /// <summary>The identifier of the first connect server.</summary>
    public const int ConnectServer = 0x10000;

    /// <summary>The identifier of the first chat server.</summary>
    public const int ChatServer = 0x20000;
}
