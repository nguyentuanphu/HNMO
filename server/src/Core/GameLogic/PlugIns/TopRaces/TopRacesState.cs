// <copyright file="TopRacesState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.TopRaces;

/// <summary>Persisted standings, history, and owed rewards for <see cref="TopRacesPlugIn"/>.</summary>
public sealed class TopRacesState
{
    /// <summary>Gets or sets active race period boards keyed by <c>{raceId}|{periodKey}</c>.</summary>
    public Dictionary<string, RaceBoard> ActiveBoards { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets finished race history (newest first).</summary>
    public List<FinishedRaceRecord> History { get; set; } = [];

    /// <summary>Gets or sets owed Zen/item rewards keyed by account login.</summary>
    public Dictionary<string, List<OwedRaceReward>> OwedByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Standings for a single race period.</summary>
    public sealed class RaceBoard
    {
        /// <summary>Gets or sets the race ID.</summary>
        public string RaceId { get; set; } = string.Empty;

        /// <summary>Gets or sets the period key.</summary>
        public string PeriodKey { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC window start.</summary>
        public DateTime StartUtc { get; set; }

        /// <summary>Gets or sets the UTC window end.</summary>
        public DateTime EndUtc { get; set; }

        /// <summary>Gets or sets a value indicating whether prizes were paid.</summary>
        public bool Paid { get; set; }

        /// <summary>Gets or sets participant scores keyed by character name.</summary>
        public Dictionary<string, ParticipantScore> Scores { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Score entry for a participant.</summary>
    public sealed class ParticipantScore
    {
        /// <summary>Gets or sets the account login.</summary>
        public string Login { get; set; } = string.Empty;

        /// <summary>Gets or sets the character name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the base class index (0..6).</summary>
        public int ClassIndex { get; set; }

        /// <summary>Gets or sets the current score value.</summary>
        public long Value { get; set; }
    }

    /// <summary>A finished race summary kept in history.</summary>
    public sealed class FinishedRaceRecord
    {
        /// <summary>Gets or sets the race ID.</summary>
        public string RaceId { get; set; } = string.Empty;

        /// <summary>Gets or sets the English title.</summary>
        public string TitleEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese title.</summary>
        public string TitleVi { get; set; } = string.Empty;

        /// <summary>Gets or sets the race kind.</summary>
        public TopRaceKind Kind { get; set; }

        /// <summary>Gets or sets the race period.</summary>
        public TopRacePeriod Period { get; set; }

        /// <summary>Gets or sets the period key.</summary>
        public string PeriodKey { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC start.</summary>
        public DateTime StartUtc { get; set; }

        /// <summary>Gets or sets the UTC end.</summary>
        public DateTime EndUtc { get; set; }

        /// <summary>Gets or sets whether prizes were paid.</summary>
        public bool Paid { get; set; }

        /// <summary>Gets or sets the top winners.</summary>
        public List<ParticipantScore> Top { get; set; } = [];
    }

    /// <summary>An owed Zen/item reward for a race winner.</summary>
    public sealed class OwedRaceReward
    {
        /// <summary>Gets or sets the unique owed ID.</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

        /// <summary>Gets or sets the race ID.</summary>
        public string RaceId { get; set; } = string.Empty;

        /// <summary>Gets or sets the English title.</summary>
        public string TitleEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese title.</summary>
        public string TitleVi { get; set; } = string.Empty;

        /// <summary>Gets or sets the period key.</summary>
        public string Period { get; set; } = string.Empty;

        /// <summary>Gets or sets the awarded rank.</summary>
        public int Rank { get; set; }

        /// <summary>Gets or sets the owed Zen.</summary>
        public long Zen { get; set; }

        /// <summary>Gets or sets the owed item spec.</summary>
        public string ItemSpec { get; set; } = string.Empty;
    }
}
