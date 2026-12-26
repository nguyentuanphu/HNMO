// <copyright file="BotTestPartLog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Numerics;
using System.Threading;

/// <summary>
/// Counts for each part of the game what worked and what didn't. A fault also goes to the list of problems.
/// </summary>
internal sealed class BotTestPartLog(BotTestProblemLog problems)
{
    private readonly Lock _sync = new();
    private readonly Dictionary<BotTestParts, Entry> _entries = [];
    private bool _isClosed;

    /// <summary>
    /// Nothing counts any more: the run is over, and its bots leave in the middle of what they do.
    /// </summary>
    public void Close()
    {
        lock (this._sync)
        {
            this._isClosed = true;
        }
    }

    /// <summary>
    /// Gets how the parts went.
    /// </summary>
    /// <param name="parts">The parts which the host chose.</param>
    /// <returns>One line for each, also for those which never came up.</returns>
    public IReadOnlyList<BotTestPartReport> GetReport(BotTestParts parts)
    {
        lock (this._sync)
        {
            return [.. Enum.GetValues<BotTestParts>()
                .Where(part => BitOperations.IsPow2((int)part) && parts.HasFlag(part))
                .Select(part => this._entries.TryGetValue(part, out var entry)
                    ? new BotTestPartReport(part, entry.Worked, entry.Bots.Count, entry.Faults, entry.LastFault)
                    : new BotTestPartReport(part, 0, 0, 0, null))];
        }
    }

    /// <summary>
    /// Something worked.
    /// </summary>
    /// <param name="part">The part.</param>
    /// <param name="bot">The name of the bot.</param>
    public void Work(BotTestParts part, string bot)
    {
        lock (this._sync)
        {
            if (this._isClosed)
            {
                return;
            }

            var entry = this.GetEntry(part);
            entry.Worked++;
            entry.Bots.Add(bot);
        }
    }

    /// <summary>
    /// Something didn't work.
    /// </summary>
    /// <param name="part">The part.</param>
    /// <param name="bot">The bot.</param>
    /// <param name="fault">What went wrong, without names, so that the same fault is kept once.</param>
    /// <param name="details">What it was about.</param>
    public void Fail(BotTestParts part, Player bot, string fault, string? details = null)
    {
        var text = details is null ? fault : $"{fault} ({details})";
        lock (this._sync)
        {
            if (this._isClosed)
            {
                return;
            }

            var entry = this.GetEntry(part);
            entry.Faults++;
            entry.LastFault = text;
        }

        problems.Add(true, part.ToString(), fault, text, null, (bot.Name, bot.CurrentMap?.Definition.Name.ToString()));
    }

    private Entry GetEntry(BotTestParts part)
    {
        if (!this._entries.TryGetValue(part, out var entry))
        {
            this._entries.Add(part, entry = new Entry());
        }

        return entry;
    }

    private sealed class Entry
    {
        public int Worked { get; set; }

        public int Faults { get; set; }

        public string? LastFault { get; set; }

        public HashSet<string> Bots { get; } = new(StringComparer.Ordinal);
    }
}
