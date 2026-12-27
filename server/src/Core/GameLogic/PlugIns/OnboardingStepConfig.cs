// <copyright file="OnboardingStepConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Defines a single onboarding guide step and its completion reward.</summary>
public class OnboardingStepConfig
{
    /// <summary>Gets or sets the unique step identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the step is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the step is optional for completion.</summary>
    public bool Optional { get; set; }

    /// <summary>Gets or sets the step tracking kind (<c>TalkToNpc</c>, <c>KillMonsters</c>, <c>UseItem</c>, <c>ReachLevel</c>, <c>AddStatPoints</c>, <c>UseSkill</c>, <c>OpenMissions</c>, <c>JoinParty</c>, <c>OpenCashShop</c>, <c>WalkTo</c>, <c>EnterMap</c>).</summary>
    public string Kind { get; set; } = "TalkToNpc";

    /// <summary>Gets or sets the target count or level threshold.</summary>
    public int Target { get; set; } = 1;

    /// <summary>Gets or sets the optional NPC number filter (0 = any).</summary>
    public int NpcNumber { get; set; }

    /// <summary>Gets or sets the optional map number filter (-1 = any).</summary>
    public int MapNumber { get; set; } = -1;

    /// <summary>Gets or sets the optional target X coordinate.</summary>
    public int X { get; set; }

    /// <summary>Gets or sets the optional target Y coordinate.</summary>
    public int Y { get; set; }

    /// <summary>Gets or sets the arrival radius for coordinate steps.</summary>
    public int Radius { get; set; } = 4;

    /// <summary>Gets or sets the optional monster number filter (0 = any).</summary>
    public int MonsterNumber { get; set; }

    /// <summary>Gets or sets the optional item group filter (-1 = any).</summary>
    public int ItemGroup { get; set; } = -1;

    /// <summary>Gets or sets the optional item number filter (-1 = any).</summary>
    public int ItemNumber { get; set; } = -1;

    /// <summary>Gets or sets the optional skill number filter (0 = any).</summary>
    public int SkillNumber { get; set; }

    /// <summary>Gets or sets the English step title.</summary>
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese step title.</summary>
    public string TitleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the English guide hint.</summary>
    public string HintEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese guide hint.</summary>
    public string HintVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the step reward.</summary>
    public HnmoRewardConfig Reward { get; set; } = new();
}
