// <copyright file="CustomModuleEnvelope.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Signed pack envelope delivered to the server for custom cosmetic and PvM modules.</summary>
public sealed record CustomModuleEnvelope
{
    /// <summary>Gets the target host identifier.</summary>
    public string HostId { get; init; } = string.Empty;

    /// <summary>Gets the canonical season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    public string SeasonKey { get; init; } = string.Empty;

    /// <summary>Gets the season code (<c>s63</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    public string SeasonCode { get; init; } = string.Empty;

    /// <summary>Gets the eligible tier identifier.</summary>
    public string Tier { get; init; } = string.Empty;

    /// <summary>Gets the strictly increasing monotonic revision number.</summary>
    public long Revision { get; init; }

    /// <summary>Gets the UTC issuance timestamp.</summary>
    public DateTime IssuedAtUtc { get; init; }

    /// <summary>Gets the UTC expiration timestamp.</summary>
    public DateTime ExpiresAtUtc { get; init; }

    /// <summary>Gets the unique anti-replay nonce.</summary>
    public string Nonce { get; init; } = string.Empty;

    /// <summary>Gets the optional SHA-256 hex integrity hash of the canonical serialized <see cref="Data"/> payload.</summary>
    public string? IntegrityHashSha256 { get; init; }

    /// <summary>Gets the per-module switches requested by the pack.</summary>
    public CustomModuleSwitches ModuleSwitches { get; init; } = CustomModuleSwitches.AllOff;

    /// <summary>Gets the verified signed policy switches embedded in the envelope.</summary>
    public CustomModuleSwitches PolicySwitches { get; init; } = CustomModuleSwitches.AllOff;

    /// <summary>Gets the typed data slices.</summary>
    public CustomModulePackData Data { get; init; } = CustomModulePackData.Empty;
}
