// <copyright file="OnboardingExperienceBuffConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for the starter experience buff granted during onboarding.</summary>
public class OnboardingExperienceBuffConfig
{
    /// <summary>Gets or sets a value indicating whether the starter experience buff is granted.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the backing seal/buff item group.</summary>
    public byte ItemGroup { get; set; } = 13;

    /// <summary>Gets or sets the backing seal/buff item number.</summary>
    public short ItemNumber { get; set; } = 43;

    /// <summary>Gets or sets the buff duration in minutes.</summary>
    public int Minutes { get; set; } = 60;
}
