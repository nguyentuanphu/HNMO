// <copyright file="WorldBossesState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

/// <summary>Persisted weekly rankings, owed rewards, and recent boss notices for <see cref="WorldBossesPlugIn"/>.</summary>
public sealed class WorldBossesState
{
    /// <summary>Gets or sets the active Monday-based week key (<c>yyyy-MM-dd</c>).</summary>
    public string WeekKey { get; set; } = string.Empty;

    /// <summary>Gets or sets weekly scores keyed by category then login/character.</summary>
    public Dictionary<WeeklyCategory, Dictionary<string, int>> WeeklyScores { get; set; } = new();

    /// <summary>Gets or sets the Castle Siege winning guild name for the current week.</summary>
    public string CastleSiegeGuildName { get; set; } = string.Empty;

    /// <summary>Gets or sets owed Zen/item rewards keyed by account login.</summary>
    public Dictionary<string, List<OwedBossReward>> OwedByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the latest 8 boss announcements.</summary>
    public List<BossAnnouncement> Announcements { get; set; } = [];

    /// <summary>Gets or sets the week key that was last paid out.</summary>
    public string LastPaidWeekKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the previous week's final top-10 snapshot.</summary>
    public Dictionary<WeeklyCategory, List<KeyValuePair<string, int>>> LastWeek { get; set; } = new();

    /// <summary>An owed reward awaiting inventory delivery.</summary>
    public sealed class OwedBossReward
    {
        /// <summary>Gets or sets the unique owed ID.</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

        /// <summary>Gets or sets the English boss name.</summary>
        public string BossEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese boss name.</summary>
        public string BossVi { get; set; } = string.Empty;

        /// <summary>Gets or sets the reward tier name.</summary>
        public string Tier { get; set; } = string.Empty;

        /// <summary>Gets or sets the owed Zen.</summary>
        public long Zen { get; set; }

        /// <summary>Gets or sets the owed item spec.</summary>
        public string ItemSpec { get; set; } = string.Empty;
    }

    /// <summary>A recorded boss announcement for website display.</summary>
    public sealed class BossAnnouncement
    {
        /// <summary>Gets or sets the announcement type (<c>soon</c>, <c>spawn</c>, <c>kill</c>, <c>escape</c>).</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>Gets or sets the boss ID.</summary>
        public string BossId { get; set; } = string.Empty;

        /// <summary>Gets or sets the English message.</summary>
        public string TextEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese message.</summary>
        public string TextVi { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC timestamp.</summary>
        public DateTime AtUtc { get; set; }
    }
}
