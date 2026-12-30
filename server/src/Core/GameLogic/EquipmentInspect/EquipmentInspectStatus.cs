// <copyright file="EquipmentInspectStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EquipmentInspect;

/// <summary>Outcome status returned by <see cref="EquipmentInspectService"/>.</summary>
public enum EquipmentInspectStatus
{
    /// <summary>The target's equipped items were returned.</summary>
    Ok,

    /// <summary>The target has hidden their equipment via privacy settings.</summary>
    HiddenByPlayer,

    /// <summary>The target is farther than the allowed inspect range.</summary>
    OutOfRange,

    /// <summary>The target is on a different map than the viewer.</summary>
    DifferentMap,

    /// <summary>The target is missing, offline, or in another realm.</summary>
    TargetNotFound,

    /// <summary>The viewer exceeded the inspect request rate limit.</summary>
    RateLimited,

    /// <summary>The viewer is not in a valid entered-world state.</summary>
    InvalidViewer,
}
