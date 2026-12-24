// <copyright file="ImperialGuardianEventDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>The settings of the Imperial Guardian. Everything in them is a number, and a new object already has the usual values.</summary>
public class ImperialGuardianEventDefinition
{
    /// <summary>Gets or sets the time between the end of a zone and the beginning of the next one.</summary>
    public TimeSpan StandbyDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets the time to defeat the monsters of a zone.</summary>
    public TimeSpan ZoneDuration { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Gets or sets a value indicating whether the next zone comes as soon as the monsters are dead, and not when the time is over.</summary>
    public bool StartNextZoneWhenCleared { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether only parties can enter.</summary>
    public bool IsPartyRequired { get; set; } = true;

    /// <summary>Gets or sets the day which is always played, from 1 for Monday to 7 for Sunday; with 0 it's the one of the calendar.</summary>
    public byte FixedDay { get; set; }

    /// <summary>Gets or sets the numbers of the gates which block the way.</summary>
    public IList<short> BlockingGateNumbers { get; set; } = [524, 525, 527, 528];

    /// <summary>Gets or sets the numbers of the gates which can be attacked as soon as the monsters come.</summary>
    public IList<short> EarlyAttackableGateNumbers { get; set; } = [525, 528];

    /// <summary>Gets or sets the numbers of the gates and statues which can be attacked when the monsters are dead.</summary>
    public IList<short> LateAttackableGateNumbers { get; set; } = [524, 526, 527];

    /// <summary>Gets or sets the numbers of the traps.</summary>
    public IList<short> TrapNumbers { get; set; } = [523];

    /// <summary>Gets or sets the fragments which the bosses drop.</summary>
    public IList<ImperialGuardianFragmentDrop> FragmentDrops { get; set; } =
    [
        new() { MonsterNumber = 508, ItemNumber = 103 },
        new() { MonsterNumber = 509, ItemNumber = 104 },
        new() { MonsterNumber = 510, ItemNumber = 105 },
        new() { MonsterNumber = 511, ItemNumber = 106 },
        new() { MonsterNumber = 507, ItemNumber = 107 },
        new() { MonsterNumber = 506, ItemNumber = 108 },
    ];

    /// <summary>Gets or sets the chances in percent for one fragment, for two, and so on.</summary>
    public IList<int> FragmentCountChances { get; set; } = [50, 29, 21];

    /// <summary>Gets or sets the experience for the last zone.</summary>
    public IList<ImperialGuardianExperienceReward> ExperienceRewards { get; set; } = [new() { MaximumPlayerLevel = int.MaxValue, Experience = 100_000 }];

    /// <summary>Gets or sets the factor of the experience on Sundays.</summary>
    public int SundayExperienceMultiplier { get; set; } = 2;

    /// <summary>Gets or sets how strong monsters, gates and statues are. Without any row they are as they are.</summary>
    public IList<ImperialGuardianMonsterScaling> MonsterScalings { get; set; } = [];

    /// <summary>Gets or sets the chance in percent that a monster uses a skill instead of its usual attack.</summary>
    public int SkillChance { get; set; } = 30;

    /// <summary>Gets or sets the skills of the monsters.</summary>
    public IList<ImperialGuardianMonsterSkill> MonsterSkills { get; set; } =
    [
        Skill(504, 67, 0),
        Skill(504, 64, 3, isAroundMonster: true),
        Skill(504, 65, 5),
        Skill(504, 66, 5, isAroundMonster: true),
        Skill(505, 55, 0, stunChance: 10, stunSeconds: 5),
        Skill(505, 61, 10),
        Skill(506, 60, 10, stunChance: 30, stunSeconds: 2),
        Skill(506, 52, 10, stunChance: 30, stunSeconds: 2),
        Skill(507, 62, 6),
        Skill(507, 63, 3),
        Skill(508, 57, 10),
        Skill(508, 58, 5, isAroundMonster: true),
        Skill(509, 60, 10, stunChance: 30, stunSeconds: 2),
        Skill(509, 61, 10),
        Skill(510, 58, 5, isAroundMonster: true),
        Skill(510, 60, 10, stunChance: 30, stunSeconds: 2),
        Skill(511, 58, 5, isAroundMonster: true),
        Skill(511, 60, 10, stunChance: 30, stunSeconds: 2),
        Skill(512, 47, 6),
        Skill(512, 48, 3),
        Skill(513, 47, 6),
        Skill(513, 49, 10, isAroundMonster: true),
        Skill(514, 47, 6),
        Skill(514, 50, 0, stunChance: 10, stunSeconds: 5),
        Skill(515, 51, 0),
        Skill(515, 52, 10, stunChance: 30, stunSeconds: 2),
        Skill(516, 47, 6),
        Skill(516, 53, 10),
        Skill(517, 54, 3),
        Skill(517, 55, 0, stunChance: 10, stunSeconds: 5),
        Skill(517, 56, 0, stunChance: 30, stunSeconds: 2),
    ];

    /// <summary>Gets or sets the health in percent at which a monster gets furious; with 0 it never does.</summary>
    public int RageHealthPercentage { get; set; }

    /// <summary>Gets or sets the number of the skill which is shown when a monster gets furious.</summary>
    public short RageSkillNumber { get; set; } = 59;

    /// <summary>Gets or sets the numbers of the monsters which can get furious.</summary>
    public IList<short> RageMonsterNumbers { get; set; } = [504, 505, 506, 507, 508, 509, 510, 511];

    /// <summary>Gets or sets what a furious monster gets in addition to its damage and its defense.</summary>
    public int RageBonus { get; set; } = 150;

    private static ImperialGuardianMonsterSkill Skill(short monster, short number, int radius, bool isAroundMonster = false, int stunChance = 0, int stunSeconds = 0)
        => new() { MonsterNumber = monster, SkillNumber = number, Radius = radius, IsAroundMonster = isAroundMonster, StunChance = stunChance, StunDuration = TimeSpan.FromSeconds(stunSeconds) };
}
