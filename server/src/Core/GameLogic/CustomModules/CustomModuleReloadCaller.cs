// <copyright file="CustomModuleReloadCaller.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Caller identity and language context for host-only custom module reload operations.</summary>
/// <param name="IsAuthenticated">Whether the caller is authenticated.</param>
/// <param name="IsHost">Whether the caller is an authorized host operator (never a player).</param>
/// <param name="Name">Caller name for diagnostics.</param>
/// <param name="Vietnamese">Whether messages should be localized in Vietnamese.</param>
public sealed record CustomModuleReloadCaller(bool IsAuthenticated, bool IsHost, string Name, bool Vietnamese = false)
{
    /// <summary>Creates an anonymous caller.</summary>
    /// <param name="vietnamese">Whether to localize errors in Vietnamese.</param>
    /// <returns>The anonymous caller.</returns>
    public static CustomModuleReloadCaller Anonymous(bool vietnamese = false) => new(false, false, string.Empty, vietnamese);

    /// <summary>Creates an authenticated non-host player caller.</summary>
    /// <param name="name">The player name.</param>
    /// <param name="vietnamese">Whether to localize errors in Vietnamese.</param>
    /// <returns>The player caller.</returns>
    public static CustomModuleReloadCaller Player(string name, bool vietnamese = false) => new(true, false, name, vietnamese);

    /// <summary>Creates an authorized host operator caller.</summary>
    /// <param name="name">The host operator name.</param>
    /// <param name="vietnamese">Whether to localize messages in Vietnamese.</param>
    /// <returns>The host caller.</returns>
    public static CustomModuleReloadCaller Host(string name, bool vietnamese = false) => new(true, true, name, vietnamese);
}
