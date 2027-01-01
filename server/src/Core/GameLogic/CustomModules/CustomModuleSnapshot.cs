// <copyright file="CustomModuleSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Immutable validated custom module bundle snapshot swapped atomically into memory.</summary>
public sealed record CustomModuleSnapshot
{
    /// <summary>Gets the all-off default snapshot containing no active modules or data.</summary>
    public static CustomModuleSnapshot Empty { get; } = new();

    /// <summary>Gets a value indicating whether a signed bundle is currently loaded.</summary>
    public bool IsLoaded { get; init; }

    /// <summary>Gets the monotonic revision of the loaded bundle.</summary>
    public long Revision { get; init; }

    /// <summary>Gets the bound host identifier.</summary>
    public string HostId { get; init; } = string.Empty;

    /// <summary>Gets the bound canonical season key.</summary>
    public string SeasonKey { get; init; } = string.Empty;

    /// <summary>Gets the tier of the loaded bundle.</summary>
    public string Tier { get; init; } = string.Empty;

    /// <summary>Gets the effective module switches (module AND signed policy AND local host).</summary>
    public CustomModuleSwitches EffectiveSwitches { get; init; } = CustomModuleSwitches.AllOff;

    /// <summary>Gets the validated pack data slices.</summary>
    public CustomModulePackData Data { get; init; } = CustomModulePackData.Empty;

    /// <summary>Gets the UTC timestamp when this snapshot was loaded.</summary>
    public DateTime LoadedAtUtc { get; init; }

    /// <summary>Gets the optional UTC expiration timestamp of the loaded signed envelope.</summary>
    public DateTime? ExpiresAtUtc { get; init; }
}
