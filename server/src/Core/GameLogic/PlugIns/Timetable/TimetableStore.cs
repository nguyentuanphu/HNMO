// <copyright file="TimetableStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Timetable;

using HNMO.DataModel.Configuration;

/// <summary>Persists recent Find-the-GM winners for <see cref="TimetablePlugIn"/>.</summary>
public static class TimetableStore
{
    /// <summary>The JSON section key inside <c>hnmo-state.json</c>.</summary>
    public const string SectionKey = "timetable";

    /// <summary>Maximum number of Find-the-GM winner entries retained.</summary>
    public const int MaxWinners = 20;

    /// <summary>Reads stored Find-the-GM winners.</summary>
    /// <param name="store">The state store.</param>
    /// <param name="fileName">The state file path.</param>
    /// <returns>The stored winners, newest first.</returns>
    public static IReadOnlyList<FindGmWinnerEntry> ReadWinners(IHnmoStateStore store, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(store);
        var state = store.Read<TimetablePersistedState>(fileName, SectionKey);
        return state?.FindGmWinners ?? [];
    }

    /// <summary>Records a Find-the-GM winner and trims history to <see cref="MaxWinners"/>.</summary>
    /// <param name="store">The state store.</param>
    /// <param name="fileName">The state file path.</param>
    /// <param name="entry">The winner entry.</param>
    public static void RecordWinner(IHnmoStateStore store, string? fileName, FindGmWinnerEntry entry)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(entry);

        store.Update<TimetablePersistedState>(
            fileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new TimetablePersistedState();
                state.FindGmWinners.Insert(0, entry);
                if (state.FindGmWinners.Count > MaxWinners)
                {
                    state.FindGmWinners.RemoveRange(MaxWinners, state.FindGmWinners.Count - MaxWinners);
                }

                return state;
            });
    }

    /// <summary>A persisted Find-the-GM winner record.</summary>
    public sealed class FindGmWinnerEntry
    {
        /// <summary>Gets or sets the winning character name.</summary>
        public string CharacterName { get; set; } = string.Empty;

        /// <summary>Gets or sets the map name where the GM was found.</summary>
        public string MapName { get; set; } = string.Empty;

        /// <summary>Gets or sets the coin reward amount.</summary>
        public int Coins { get; set; }

        /// <summary>Gets or sets the coin currency.</summary>
        public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

        /// <summary>Gets or sets the Zen reward amount.</summary>
        public long Zen { get; set; }

        /// <summary>Gets or sets the UTC timestamp of the win.</summary>
        public DateTime WonAtUtc { get; set; }
    }

    private sealed class TimetablePersistedState
    {
        public List<FindGmWinnerEntry> FindGmWinners { get; set; } = [];
    }
}
