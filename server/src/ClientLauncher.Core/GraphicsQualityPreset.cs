// <copyright file="GraphicsQualityPreset.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Graphics quality presets mapped to <c>config.ini</c> <c>[Render]</c> toggles.
/// </summary>
public enum GraphicsQualityPreset
{
    /// <summary>Lowest GPU load: enhanced lighting, dynamic lights, and post-processing disabled.</summary>
    Low,

    /// <summary>Balanced load: enhanced lighting and dynamic lights enabled; post-processing off.</summary>
    Medium,

    /// <summary>Full visual effects: enhanced lighting, dynamic lights, and post-processing enabled.</summary>
    High,
}
