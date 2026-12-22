// <copyright file="AreaSkillSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The settings of an area skill.
/// </summary>
[Cloneable]
public partial class AreaSkillSettings
{
    /// <summary>Gets or sets a value indicating whether the frustum filter is used.</summary>
    public bool UseFrustumFilter { get; set; }

    /// <summary>Gets or sets the width at the start of the frustum.</summary>
    public float FrustumStartWidth { get; set; }

    /// <summary>Gets or sets the width at the end of the frustum.</summary>
    public float FrustumEndWidth { get; set; }

    /// <summary>Gets or sets the distance of the frustum.</summary>
    public float FrustumDistance { get; set; }

    /// <summary>Gets or sets a value indicating whether the filter of the target area is used.</summary>
    public bool UseTargetAreaFilter { get; set; }

    /// <summary>Gets or sets the diameter of the target area.</summary>
    public float TargetAreaDiameter { get; set; }

    /// <summary>Gets or sets a value indicating whether deferred hits are used.</summary>
    public bool UseDeferredHits { get; set; }

    /// <summary>Gets or sets the delay per distance of one.</summary>
    public TimeSpan DelayPerOneDistance { get; set; }

    /// <summary>Gets or sets the delay between hits.</summary>
    public TimeSpan DelayBetweenHits { get; set; }

    /// <summary>Gets or sets the minimum number of hits per target.</summary>
    public int MinimumNumberOfHitsPerTarget { get; set; }

    /// <summary>Gets or sets the maximum number of hits per target.</summary>
    public int MaximumNumberOfHitsPerTarget { get; set; }

    /// <summary>Gets or sets the minimum number of hits per attack.</summary>
    public int MinimumNumberOfHitsPerAttack { get; set; }

    /// <summary>Gets or sets the maximum number of hits per attack.</summary>
    public int MaximumNumberOfHitsPerAttack { get; set; }

    /// <summary>Gets or sets the multiplier of the hit chance per distance.</summary>
    public float HitChancePerDistanceMultiplier { get; set; }

    /// <summary>Gets or sets the number of projectiles.</summary>
    public int ProjectileCount { get; set; }

    /// <summary>Gets or sets the range of the effect.</summary>
    public int EffectRange { get; set; }

    /// <inheritdoc />
    public override string ToString() => typeof(AreaSkillSettings).GetTypeCaption();
}
