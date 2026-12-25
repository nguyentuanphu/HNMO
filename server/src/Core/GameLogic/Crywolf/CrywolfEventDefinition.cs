// <copyright file="CrywolfEventDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using System.Text.Json.Serialization;

using HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>The settings of the fight for Crywolf.</summary>
public class CrywolfEventDefinition
{
    /// <summary>Gets or sets the number of the only server on which the fight takes place.</summary>
    public byte GameServerId { get; set; }

    /// <summary>Gets or sets the number of the fortress.</summary>
    public short MapNumber { get; set; } = 34;

    /// <summary>Gets or sets the days on which the event begins.</summary>
    public IList<DayOfWeek> StartDays { get; set; } = [];

    /// <summary>Gets or sets the times at which it begins, in the time zone of the server.</summary>
    public IList<TimeOnly> StartTimes { get; set; } = [];

    /// <summary>Gets or sets how long it's announced while the usual monsters are still there.</summary>
    public TimeSpan Notify1Duration { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Gets or sets how long it's announced after that.</summary>
    public TimeSpan Notify2Duration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets the time for the contracts before the attack.</summary>
    public TimeSpan ReadyDuration { get; set; } = TimeSpan.FromSeconds(150);

    /// <summary>Gets or sets the longest time of the fight.</summary>
    public TimeSpan BattleDuration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Gets or sets how long the result is shown.</summary>
    public TimeSpan EndDuration { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Gets or sets the time after which the event is over.</summary>
    public TimeSpan EndCycleDuration { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets the time between two announcements.</summary>
    public TimeSpan NotificationInterval { get; set; } = TimeSpan.FromSeconds(70);

    /// <summary>Gets or sets when the army attacks the statue, from the beginning of the fight on.</summary>
    public TimeSpan StatueAttackDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets when Balgass comes, from the beginning of the fight on.</summary>
    public TimeSpan BalgassAppearanceDelay { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Gets or sets the numbers of the altars, in the order of the client.</summary>
    public IList<short> AltarNumbers { get; set; } = [];

    /// <summary>Gets or sets the number of the statue of the wolf.</summary>
    public short StatueNumber { get; set; } = 204;

    /// <summary>Gets or sets the numbers of the only other characters who stay when the others hide.</summary>
    public IList<short> AlwaysVisibleNpcNumbers { get; set; } = [];

    /// <summary>Gets or sets the number of those who lead a group.</summary>
    public short DarkElfNumber { get; set; } = 340;

    /// <summary>Gets or sets the groups of the army.</summary>
    public IList<CrywolfMonsterGroup> MonsterGroups { get; set; } = [];

    /// <summary>Gets or sets the number of the wave with Balgass.</summary>
    public byte BalgassWaveNumber { get; set; } = 5;

    /// <summary>Gets or sets the column to which Balgass goes.</summary>
    public byte BalgassGoalX { get; set; } = 121;

    /// <summary>Gets or sets the row to which Balgass goes.</summary>
    public byte BalgassGoalY { get; set; } = 36;

    /// <summary>Gets or sets how far away from its leader a soldier stands still.</summary>
    public int FollowLeaderDistance { get; set; } = 6;

    /// <summary>Gets or sets the time after which each leader brings back one soldier.</summary>
    public TimeSpan MemberReviveInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets the number of the skill with which a leader does that.</summary>
    public short ReviveSkillNumber { get; set; } = 6;

    /// <summary>Gets or sets the chance that a monster uses one of its skills for an attack, in percent.</summary>
    public int SkillChance { get; set; } = 75;

    /// <summary>Gets or sets the skills of the monsters.</summary>
    public IList<CrywolfMonsterSkill> MonsterSkills { get; set; } = [];

    /// <summary>Gets or sets the ballistas.</summary>
    public IList<CrywolfBallista> Ballistas { get; set; } = [];

    /// <summary>Gets or sets how far a shot misses its target at most, in each direction.</summary>
    public int BallistaTargetSpread { get; set; } = 4;

    /// <summary>Gets or sets how far away from the hit players see a shot.</summary>
    public int BallistaEffectRadius { get; set; } = 10;

    /// <summary>Gets or sets how far away from the hit players are hurt.</summary>
    public int BallistaHitRadius { get; set; } = 6;

    /// <summary>Gets or sets the time between two actions of Balgass.</summary>
    public TimeSpan BalgassActionInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets or sets the health below which Balgass tries to escape.</summary>
    public int BalgassEscapeHealth { get; set; } = 10_000;

    /// <summary>Gets or sets the chance for that in percent.</summary>
    public int BalgassEscapeChance { get; set; } = 70;

    /// <summary>Gets or sets how far it escapes.</summary>
    public int BalgassEscapeDistance { get; set; } = 5;

    /// <summary>Gets or sets the numbers of the classes which can protect an altar.</summary>
    public IList<byte> ContractCharacterClassNumbers { get; set; } = [];

    /// <summary>Gets or sets the lowest level for a contract.</summary>
    public int MinimumContractLevel { get; set; } = 260;

    /// <summary>Gets or sets how often a contract can begin at each altar. Those which fail count, too.</summary>
    public int ContractsPerAltar { get; set; } = 2;

    /// <summary>Gets or sets after which time a contract is valid.</summary>
    public TimeSpan ContractDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets the time after the end of a contract until the next one.</summary>
    public TimeSpan AltarCooldown { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets what the monsters are worth.</summary>
    public IList<CrywolfMonsterScore> MonsterScores { get; set; } = [];

    /// <summary>Gets or sets the points for a contract which is valid at the end.</summary>
    public int ContractorScore { get; set; } = 6000;

    /// <summary>Gets or sets the lowest points of each rank from the second one on.</summary>
    public IList<int> RankScores { get; set; } = [];

    /// <summary>Gets or sets the experience of each rank.</summary>
    public IList<int> RankExperience { get; set; } = [];

    /// <summary>Gets or sets how much of the experience there is after a defeat, in percent.</summary>
    public int FailedExperiencePercentage { get; set; } = 10;

    /// <summary>Gets or sets how many of the best players are honoured.</summary>
    public int HeroCount { get; set; } = 5;

    /// <summary>Gets or sets the group of the reward.</summary>
    public byte RewardItemGroup { get; set; } = 14;

    /// <summary>Gets or sets the number of the reward in its group.</summary>
    public short RewardItemNumber { get; set; } = 13;

    /// <summary>Gets or sets a value indicating whether a victory has advantages.</summary>
    public bool IsBenefitActive { get; set; } = true;

    /// <summary>Gets or sets the health of all monsters after a victory, in percent.</summary>
    public int MonsterHealthBenefitPercentage { get; set; } = 90;

    /// <summary>Gets or sets what a victory adds to the chance to make the ticket for an event, in percent.</summary>
    public byte ChaosRateBenefit { get; set; } = 5;

    /// <summary>Gets or sets a value indicating whether a defeat has disadvantages.</summary>
    public bool IsPenaltyActive { get; set; }

    /// <summary>Gets or sets the items which are found less often after a defeat.</summary>
    public IList<CrywolfItemIdentifier> PenaltyJewels { get; set; } = [];

    /// <summary>Gets or sets how many of these items are left, in percent.</summary>
    public int JewelDropPenaltyPercentage { get; set; } = 70;

    /// <summary>Gets or sets the experience after a defeat, in percent.</summary>
    public int ExperiencePenaltyPercentage { get; set; } = 100;

    /// <summary>Gets the time after which a fight which another server has begun must be over.</summary>
    /// <remarks>The first announcement doesn't count, because the war only begins after it.</remarks>
    [JsonIgnore]
    public TimeSpan LongestWar => this.Notify2Duration + this.ReadyDuration + this.BattleDuration + this.EndDuration;

    /// <summary>Makes the settings which the specification gives.</summary>
    /// <returns>The settings.</returns>
    public static CrywolfEventDefinition CreateDefault() => new()
    {
        StartDays = [DayOfWeek.Wednesday, DayOfWeek.Saturday],
        StartTimes = [new(20, 30)],
        AltarNumbers = [205, 206, 207, 208, 209],
        AlwaysVisibleNpcNumbers = [406, 407],
        MonsterGroups =
        [
            new() { WaveNumber = 1, AdvanceGoalX = 128, AdvanceGoalY = 45, AttackGoalX = 126, AttackGoalY = 35 },
            new() { WaveNumber = 2, AdvanceGoalX = 109, AdvanceGoalY = 42, AttackGoalX = 125, AttackGoalY = 27 },
            new() { WaveNumber = 3, AdvanceGoalX = 123, AdvanceGoalY = 84, AttackGoalX = 121, AttackGoalY = 19 },
            new() { WaveNumber = 4, AdvanceGoalX = 119, AdvanceGoalY = 87, AttackGoalX = 119, AttackGoalY = 87 },
            new() { WaveNumber = 6, AdvanceGoalX = 105, AdvanceGoalY = 32, AttackGoalX = 120, AttackGoalY = 38 },
            new() { WaveNumber = 7, AdvanceGoalX = 89, AdvanceGoalY = 32, AttackGoalX = 115, AttackGoalY = 32 },
            new() { WaveNumber = 8, AdvanceGoalX = 83, AdvanceGoalY = 29, AttackGoalX = 109, AttackGoalY = 40 },
            new() { WaveNumber = 9, AdvanceGoalX = 65, AdvanceGoalY = 34, AttackGoalX = 65, AttackGoalY = 34 },
            new() { WaveNumber = 10, AdvanceGoalX = 136, AdvanceGoalY = 38, AttackGoalX = 117, AttackGoalY = 27 },
            new() { WaveNumber = 11, AdvanceGoalX = 134, AdvanceGoalY = 19, AttackGoalX = 117, AttackGoalY = 37 },
            new() { WaveNumber = 12, AdvanceGoalX = 177, AdvanceGoalY = 37, AttackGoalX = 131, AttackGoalY = 31 },
            new() { WaveNumber = 13, AdvanceGoalX = 179, AdvanceGoalY = 33, AttackGoalX = 179, AttackGoalY = 33 },
        ],
        Ballistas =
        [
            new() { X = 122, Y = 90, TargetX = 121, TargetY = 52 },
            new() { X = 116, Y = 90, TargetX = 120, TargetY = 35 },
            new() { X = 62, Y = 37, TargetX = 101, TargetY = 31 },
            new() { X = 62, Y = 31, TargetX = 117, TargetY = 31 },
            new() { X = 183, Y = 36, TargetX = 141, TargetY = 32 },
            new() { X = 183, Y = 30, TargetX = 125, TargetY = 31 },
        ],
        MonsterSkills =
        [
            new() { MonsterNumber = 349, SkillNumber = 12, Radius = 6, PushChance = 50, StunChance = 50, RemovedMagicEffectNumber = 2, RemoveEffectChance = 50 },
            new() { MonsterNumber = 349, SkillNumber = 13, Radius = 6, PushChance = 50, StunChance = 75 },
            new() { MonsterNumber = 340, SkillNumber = 8, StunChance = 50 },
            new() { MonsterNumber = 344, SkillNumber = 9, RemovedMagicEffectNumber = 2, RemoveEffectChance = 50 },
            new() { MonsterNumber = 345, SkillNumber = 10, ManaDecreaseChance = 50, AbilityDecreaseChance = 50 },
            new() { MonsterNumber = 341, SkillNumber = 11, Radius = 6, PushChance = 50 },
        ],
        ContractCharacterClassNumbers = [8, 10, 11],
        MonsterScores =
        [
            new() { MonsterNumber = 349, Score = 7000 },
            new() { MonsterNumber = 340, Score = 3000 },
            new() { MonsterNumber = 348, Score = 1000 },
            new() { MonsterNumber = 341, Score = 700 },
            new() { MonsterNumber = 344, Score = 600 },
            new() { MonsterNumber = 345, Score = 600 },
        ],
        RankScores = [0, 1001, 3001, 5001, 10001],
        RankExperience = [0, 200_000, 800_000, 1_200_000, 1_800_000],
        PenaltyJewels =
        [
            new() { Group = 14, Number = 13 },
            new() { Group = 14, Number = 14 },
            new() { Group = 14, Number = 16 },
            new() { Group = 14, Number = 22 },
            new() { Group = 12, Number = 15 },
            new() { Group = 14, Number = 31 },
        ],
    };

    /// <summary>Gets the strength of the barrier around the statue.</summary>
    /// <param name="health">The present and the highest health of everybody who protects an altar.</param>
    /// <returns>The strength in percent.</returns>
    public static int GetShieldPercentage(IReadOnlyCollection<(double Current, double Maximum)> health)
        => health.Sum(x => x.Maximum) is > 0 and var maximum ? (int)Math.Clamp(Math.Floor(100 * health.Sum(x => x.Current) / maximum), 0, 100) : 0;

    /// <summary>Determines whether a group of the army comes with a wave.</summary>
    /// <param name="waveNumber">The number of the wave.</param>
    /// <returns><c>true</c> if one does.</returns>
    public bool IsArmyWave(byte waveNumber) => this.MonsterGroups.Any(x => x.WaveNumber == waveNumber);

    /// <summary>Gets the rank for some points.</summary>
    /// <param name="score">The points.</param>
    /// <returns>The rank, beginning with 0.</returns>
    public int GetRank(int score) => Math.Max(this.RankScores.Count(x => score >= x) - 1, 0);

    /// <summary>Gets the experience for a rank.</summary>
    /// <param name="rank">The rank.</param>
    /// <param name="isDefended">Whether the fortress was defended.</param>
    /// <returns>The experience.</returns>
    public int GetExperience(int rank, bool isDefended)
    {
        var experience = this.RankExperience.ElementAtOrDefault(rank);
        return isDefended ? experience : (int)((long)experience * this.FailedExperiencePercentage / 100);
    }

    /// <summary>Checks whether the event begins now.</summary>
    /// <param name="utcNow">The present time.</param>
    /// <param name="serverTimeZone">The time zone of the timetable.</param>
    /// <returns><c>true</c> if an entry was at most a few seconds ago.</returns>
    public bool IsItTimeToStart(DateTime utcNow, TimeZoneInfo serverTimeZone)
    {
        var now = TimeZoneInfo.ConvertTimeFromUtc(utcNow, serverTimeZone);
        return this.StartDays.Contains(now.DayOfWeek)
            && this.StartTimes.Any(x => now.TimeOfDay >= x.ToTimeSpan() && now.TimeOfDay - x.ToTimeSpan() <= PeriodicTaskConfiguration.StartWindow);
    }

    /// <summary>Gets when the event begins next.</summary>
    /// <param name="utcNow">The present time.</param>
    /// <param name="serverTimeZone">The time zone of the timetable.</param>
    /// <returns>The time; <c>null</c> without a timetable.</returns>
    public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone)
    {
        var today = TimeZoneInfo.ConvertTimeFromUtc(utcNow, serverTimeZone).Date;
        return Enumerable.Range(0, 15)
            .Select(x => today.AddDays(x))
            .Where(x => this.StartDays.Contains(x.DayOfWeek))
            .SelectMany(day => this.StartTimes.Select(x => day + x.ToTimeSpan()))
            .Where(x => !serverTimeZone.IsInvalidTime(x))
            .Select(x => (DateTime?)TimeZoneInfo.ConvertTimeToUtc(x, serverTimeZone))
            .Where(x => x >= utcNow)
            .Order()
            .FirstOrDefault();
    }
}
