// <copyright file="RealmAdmission.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.GameLogic;

/// <summary>Decides which of the realms may run which the host has switched on.</summary>
/// <param name="switches">What the host has switched on.</param>
/// <param name="isLinked">Whether the host is linked to the hub.</param>
/// <param name="isGrandfathered">Whether the host has had several realms since before the link was needed.</param>
/// <remarks>
/// Unconfirmed: a host without a link who has switched on several realms, but not the first one, gets none of them.
/// </remarks>
public sealed class RealmAdmission(RealmSwitches switches, bool isLinked, bool isGrandfathered)
{
    private readonly bool _canHaveSeveral = isLinked || isGrandfathered;

    /// <summary>Gets a value indicating whether the first realm starts its game servers and its chat server.</summary>
    /// <remarks>Its process always runs, because the other realms need it. So it also starts them if nothing at all is switched on.</remarks>
    public bool ShouldStartGameServers => switches.SeasonSix || switches is { SeasonNine: false, Arena: false, Classic: false };

    private bool HasOnlyOne => new[] { switches.SeasonSix, switches.SeasonNine, switches.Classic }.Count(x => x) == 1;

    /// <summary>Checks whether the process of a realm may run.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns><c>false</c>, if it has to end.</returns>
    public bool IsAdmitted(RealmKind realm) => realm switch
    {
        RealmKind.SeasonNine => switches.SeasonNine && (this._canHaveSeveral || this.HasOnlyOne),
        RealmKind.Classic => switches.Classic && (this._canHaveSeveral || this.HasOnlyOne),
        RealmKind.Arena => switches.Arena && this._canHaveSeveral && switches is not { SeasonSix: false, SeasonNine: false, Classic: false },
        _ => true,
    };
}
