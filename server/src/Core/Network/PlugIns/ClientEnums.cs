// <copyright file="ClientEnums.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.PlugIns;

/// <summary>
/// Supported client localization ordinals matching protocol identification bytes.
/// </summary>
public enum ClientLanguage
{
    /// <summary>Matches any language.</summary>
    Invariant = 0,

    /// <summary>English client.</summary>
    English = 1,

    /// <summary>Japanese client.</summary>
    Japanese = 2,

    /// <summary>Vietnamese client.</summary>
    Vietnamese = 3,

    /// <summary>Filipino client.</summary>
    Filipino = 4,

    /// <summary>Chinese client.</summary>
    Chinese = 5,

    /// <summary>Korean client.</summary>
    Korean = 6,

    /// <summary>Thai client.</summary>
    Thai = 7,
}

/// <summary>
/// Traffic flow direction used when selecting encryption pipelines.
/// </summary>
public enum DataDirection
{
    /// <summary>Packets traveling from client to server.</summary>
    ClientToServer = 0,

    /// <summary>Packets traveling from server to client.</summary>
    ServerToClient = 1,
}
