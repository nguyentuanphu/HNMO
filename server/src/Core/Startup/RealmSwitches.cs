// <copyright file="RealmSwitches.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

/// <summary>Which realms the host has switched on.</summary>
/// <param name="SeasonSix">Whether the first realm is on.</param>
/// <param name="SeasonNine">Whether the realm s9 is on.</param>
/// <param name="Arena">Whether the arena is on.</param>
/// <param name="Classic">Whether the realm classic is on.</param>
public sealed record RealmSwitches(bool SeasonSix, bool SeasonNine, bool Arena, bool Classic);
