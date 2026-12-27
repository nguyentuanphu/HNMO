// <copyright file="MissionDefinitionConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Defines a daily or weekly mission entry.</summary>
public class MissionDefinitionConfig
{
    /// <summary>Gets or sets the unique mission id.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the mission is active.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the reset cadence (<c>Daily</c> or <c>Weekly</c>).</summary>
    public string Period { get; set; } = "Daily";

    /// <summary>Gets or sets the mission tracking kind (<c>KillMonsters</c>, <c>FinishEvent</c>, <c>WinEvent</c>, <c>ChaosMachineMix</c>, <c>PickUpZen</c>, <c>PlayMinutes</c>, <c>LevelUp</c>).</summary>
    public string Kind { get; set; } = "KillMonsters";

    /// <summary>Gets or sets the target quantity.</summary>
    public int Target { get; set; } = 1;

    /// <summary>Gets or sets the optional monster number filter (0 = any).</summary>
    public int MonsterNumber { get; set; }

    /// <summary>Gets or sets the optional map number filter (-1 = any).</summary>
    public int MapNumber { get; set; } = -1;

    /// <summary>Gets or sets the optional mini-game event filter (<c>Any</c>, <c>BloodCastle</c>, <c>DevilSquare</c>, <c>ChaosCastle</c>).</summary>
    public string EventType { get; set; } = "Any";

    /// <summary>Gets or sets the English mission title.</summary>
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese mission title.</summary>
    public string TitleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the reward granted when claimed.</summary>
    public HnmoRewardConfig Reward { get; set; } = new();
}
