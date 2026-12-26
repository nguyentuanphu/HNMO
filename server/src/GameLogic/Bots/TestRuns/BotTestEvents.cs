// <copyright file="BotTestEvents.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>
/// Lets bots play the events which the host chose, all of them at once and each with bots of its own. Before and after it the bots
/// do nothing.
/// </summary>
internal sealed class BotTestEvents
{
    private static readonly TimeSpan LookInterval = TimeSpan.FromMilliseconds(250);

    private readonly BotTestWorld _world;
    private readonly IReadOnlyList<Entry> _entries;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestEvents"/> class.
    /// </summary>
    /// <param name="world">The world of the run.</param>
    /// <param name="guests">The bots of each event, all of them out of their own play.</param>
    public BotTestEvents(BotTestWorld world, IReadOnlyList<(MiniGameType Type, MiniGameDefinition? Definition, IReadOnlyList<BotTestParticipant> Bots)> guests)
    {
        this._world = world;
        this._entries = [.. guests.Select(guest => new Entry(guest.Type, guest.Definition, guest.Bots))];
    }

    /// <summary>
    /// Finds the hardest part of an event which characters of a level may enter.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <param name="type">The event.</param>
    /// <param name="level">The level.</param>
    /// <param name="isSpecial">Whether only classes play which may enter with other levels, like the Magic Gladiator.</param>
    /// <returns>The part; <c>null</c> when there is none.</returns>
    public static MiniGameDefinition? FindDefinition(GameConfiguration configuration, MiniGameType type, int level, bool isSpecial = false)
        => configuration.MiniGameDefinitions
            .Where(d => d.Type == type && !d.RequiresMasterClass && d.IsAvailable() && d.Entrance is not null
                && level == FitLevel(d, level, isSpecial))
            .MaxBy(d => d.GameLevel);

    /// <summary>
    /// Gets the level nearest to the chosen one with which a character may enter: classes like the Magic Gladiator enter the same part
    /// with a lower level than the others.
    /// </summary>
    /// <param name="definition">The part of the event.</param>
    /// <param name="level">The chosen level.</param>
    /// <param name="isSpecial">Whether the class is one of those.</param>
    /// <returns>The level.</returns>
    public static int FitLevel(MiniGameDefinition definition, int level, bool isSpecial)
        => isSpecial
            ? Math.Max(definition.MinimumSpecialCharacterLevel, Math.Min(definition.MaximumSpecialCharacterLevel, level))
            : Math.Max(definition.MinimumCharacterLevel, Math.Min(definition.MaximumCharacterLevel, level));

    /// <summary>
    /// Gets how each event went so far.
    /// </summary>
    /// <returns>One line for each event.</returns>
    public IReadOnlyList<BotTestEventReport> GetReport()
        => [.. this._entries.Select(entry =>
        {
            var samples = entry.Bots.Select(bot => bot.Latest).OfType<BotTestSample>().ToList();
            return new BotTestEventReport(
                entry.Type,
                entry.Definition?.GameLevel ?? 0,
                entry.State,
                entry.Event?.Guests.Count ?? 0,
                entry.Event?.Remaining ?? 0,
                entry.Event?.Time ?? TimeSpan.Zero,
                entry.Definition?.GameDuration ?? TimeSpan.Zero,
                samples.Sum(sample => sample.Monsters),
                samples.Sum(sample => sample.Deaths),
                samples.Sum(sample => sample.Experience),
                entry.Event?.Winner);
        })];

    /// <summary>
    /// Plays all events.
    /// </summary>
    /// <param name="cancellationToken">Ends the run.</param>
    /// <returns>The task.</returns>
    public Task PlayAsync(CancellationToken cancellationToken)
        => Task.WhenAll(this._entries.Where(entry => entry.State == BotTestEventState.Waiting).Select(entry => this.PlayAsync(entry, cancellationToken)));

    private async Task PlayAsync(Entry entry, CancellationToken cancellationToken)
    {
        foreach (var bot in entry.Bots.Select(guest => guest.Bot).OfType<BotPlayer>())
        {
            await bot.RefillAsync().ConfigureAwait(false);
            bot.IsPaused = false;
        }

        entry.Event = await BotTestEvent.EnterAsync(this._world, entry.Definition!, entry.Bots, BotTestParts.EventRun, cancellationToken).ConfigureAwait(false);
        while (!cancellationToken.IsCancellationRequested)
        {
            // Who is out, or didn't get in, waits. It would go hunting otherwise.
            foreach (var bot in entry.Bots.Select(guest => guest.Bot).OfType<BotPlayer>().Where(bot => bot.CurrentMiniGame is null))
            {
                bot.IsPaused = true;
            }

            if (entry.Event is null || entry.Event.Look() is BotTestEventState.Finished or BotTestEventState.Failed)
            {
                break;
            }

            await Task.Delay(LookInterval, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        entry.HasNoGuests = entry.Event is null;
    }

    private sealed class Entry(MiniGameType type, MiniGameDefinition? definition, IReadOnlyList<BotTestParticipant> bots)
    {
        public MiniGameType Type { get; } = type;

        public MiniGameDefinition? Definition { get; } = definition;

        public IReadOnlyList<BotTestParticipant> Bots { get; } = bots;

        public BotTestEvent? Event { get; set; }

        public bool HasNoGuests { get; set; }

        public BotTestEventState State => this.Event?.State
            ?? (this.HasNoGuests ? BotTestEventState.Failed
                : this.Definition is null || this.Bots.Count < BotTestEvent.GetNeededGuests(this.Definition) ? BotTestEventState.NotPossible
                : BotTestEventState.Waiting);
    }
}
