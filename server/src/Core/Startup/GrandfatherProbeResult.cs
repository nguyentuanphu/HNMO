// <copyright file="GrandfatherProbeResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

/// <summary>Tri-state outcome of probing whether an unlinked host qualifies for pre-link multi-realm rights.</summary>
public enum GrandfatherProbeResult
{
    /// <summary>The probe definitively determined the host does not hold multi-realm grandfather rights.</summary>
    NotGrandfathered,

    /// <summary>The probe definitively confirmed the host holds multi-realm grandfather rights.</summary>
    Grandfathered,

    /// <summary>The probe encountered a transient or inconclusive result; sealing must be deferred without granting unverified multi-realm rights.</summary>
    Unknown,
}
