// <copyright file="BotTestEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Diagnostics;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>
/// An event which bots of a test run entered. The event keeps its normal time, whatever the speed of the run is: its map is never
/// faster. Only the wait for others is left out, when everybody is in.
/// </summary>
internal sealed class BotTestEvent
{
    /// <summary>The exit countdown and the way home, after the game itself.</summary>
    private static readonly TimeSpan EndPatience = TimeSpan.FromMinutes(3);

    private static readonly EnterMiniGameAction EnterAction = new();

    private readonly BotTestWorld _world;
    private readonly BotTestParts _part;
    private readonly MiniGameContext _context;
    private readonly bool _hasEnoughGuests;
    private readonly string _name;
    private readonly DateTime _latestEnd;
    private long _start;
    private bool _isOver;
    private bool _isWaitSkipped;

    private BotTestEvent(BotTestWorld world, BotTestParts part, MiniGameDefinition definition, MiniGameContext context, IReadOnlyList<BotTestParticipant> guests, bool hasEnoughGuests)
    {
        this._world = world;
        this._part = part;
        this._context = context;
        this._hasEnoughGuests = hasEnoughGuests;
        this._name = GetName(definition);
        this._latestEnd = DateTime.UtcNow + definition.EnterDuration + definition.GameDuration + definition.ExitDuration + EndPatience;
        this.Guests = guests;
        this.Remaining = guests.Count;
    }

    /// <summary>Gets the events which are entered with a ticket, alone or with others, and need nothing else.</summary>
    public static IReadOnlyList<MiniGameType> Types { get; } = [MiniGameType.DevilSquare, MiniGameType.BloodCastle, MiniGameType.ChaosCastle];

    /// <summary>Gets the bots which got in.</summary>
    public IReadOnlyList<BotTestParticipant> Guests { get; }

    /// <summary>Gets how far it is.</summary>
    public BotTestEventState State { get; private set; } = BotTestEventState.Waiting;

    /// <summary>Gets how many bots are still inside, or were when the game itself ended.</summary>
    public int Remaining { get; private set; }

    /// <summary>Gets how long it was played.</summary>
    public TimeSpan Time { get; private set; }

    /// <summary>Gets the name of the bot which won.</summary>
    public string? Winner { get; private set; }

    /// <summary>Gets how many players an event needs.</summary>
    /// <param name="definition">The event.</param>
    /// <returns>The number.</returns>
    public static int GetNeededGuests(MiniGameDefinition definition)
        => Math.Max(definition.MinimumPlayerCount, definition.Type == MiniGameType.ChaosCastle ? ChaosCastleContext.DefaultMinimumPlayerCount : 1);

    /// <summary>Whether a bot has the level and whatever else the event asks for, except the ticket and the zen.</summary>
    /// <param name="definition">The event.</param>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c> when it has.</returns>
    public static bool MayEnter(MiniGameDefinition definition, BotPlayer bot)
    {
        var isSpecial = bot.SelectedCharacter!.IsSpecialCharacter();
        var minimum = isSpecial ? definition.MinimumSpecialCharacterLevel : definition.MinimumCharacterLevel;
        var maximum = isSpecial ? definition.MaximumSpecialCharacterLevel : definition.MaximumCharacterLevel;
        return bot.Level >= minimum && bot.Level <= maximum
            && (!definition.RequiresMasterClass || bot.SelectedCharacter!.CharacterClass?.IsMasterClass is true)
            && definition.Entrance?.Map?.TryGetRequirementError(bot, out _) is not true;
    }

    /// <summary>
    /// Gives the bots their tickets and lets them in.
    /// </summary>
    /// <param name="world">Their world.</param>
    /// <param name="definition">The event.</param>
    /// <param name="guests">The bots.</param>
    /// <param name="part">The part of the test for which a fault is written down.</param>
    /// <param name="cancellationToken">Ends the run.</param>
    /// <returns>The event; <c>null</c> when nobody got in.</returns>
    public static async ValueTask<BotTestEvent?> EnterAsync(BotTestWorld world, MiniGameDefinition definition, IReadOnlyList<BotTestParticipant> guests, BotTestParts part, CancellationToken cancellationToken)
    {
        var inside = new List<BotTestParticipant>();
        foreach (var guest in guests)
        {
            if (guest.Bot is not { } bot)
            {
                continue;
            }

            using var pause = await BotTestScript.PauseAsync(bot, cancellationToken).ConfigureAwait(false);
            if (pause is null
                || (definition.TicketItem is { } ticket && await BotTestScript.TryGiveAsync(bot, ticket, (byte)definition.TicketItemLevel).ConfigureAwait(false) is null)
                || (definition.EntranceFee > bot.Money && !bot.TryAddMoney(definition.EntranceFee - bot.Money)))
            {
                continue;
            }

            await EnterAction.TryEnterMiniGameAsync(bot, definition.Type, definition.GameLevel, 0xFF).ConfigureAwait(false);
            if (bot.CurrentMiniGame is { } game && ReferenceEquals(bot.CurrentMap, game.Map))
            {
                inside.Add(guest);
            }
            else
            {
                world.PartLog.Fail(part, bot, "A bot with a ticket and the right level wasn't let in", GetName(definition));
            }
        }

        if (inside.FirstOrDefault()?.Bot?.CurrentMiniGame is not { } context)
        {
            return null;
        }

        var needed = GetNeededGuests(definition);
        if (inside.Count < needed)
        {
            // Without this line the report says only that the event failed.
            world.PartLog.Fail(part, inside[0].Bot!, "Too few bots got into an event, so it can't begin", $"{GetName(definition)}, {inside.Count} of {needed}");
        }

        return new BotTestEvent(world, part, definition, context, inside, inside.Count >= needed);
    }

    /// <summary>
    /// Looks how far the event is, and writes down at its end whether everybody came out.
    /// </summary>
    /// <returns>How far it is.</returns>
    public BotTestEventState Look()
    {
        if (this.State is BotTestEventState.Finished or BotTestEventState.Failed)
        {
            return this.State;
        }

        var state = this._context.State;
        if (state == MiniGameState.Open && this._hasEnoughGuests && !this._isWaitSkipped)
        {
            // Everybody is in. The wait for others is the only thing which is shorter than for players. On a slow computer
            // the event may not have begun to wait yet; then the next look tries it again.
            this._isWaitSkipped = this._context.SkipCurrentWait();
        }

        if (state is MiniGameState.Playing or MiniGameState.Ended && this._start == 0)
        {
            this._start = Stopwatch.GetTimestamp();
            this.State = BotTestEventState.Playing;
        }

        if (state == MiniGameState.Playing)
        {
            this.Remaining = this.Guests.Count(this.IsInside);
        }

        if (this._start != 0 && !this._isOver)
        {
            this.Time = Stopwatch.GetElapsedTime(this._start);
            this.Winner ??= this._context.WinnerName;
            this._isOver = state is not MiniGameState.Playing;
        }

        var hasEnded = state == MiniGameState.Disposed || this._context.IsDisposed;
        if (hasEnded || DateTime.UtcNow >= this._latestEnd)
        {
            this.State = this.LookBack(hasEnded) ? BotTestEventState.Finished : BotTestEventState.Failed;
        }

        return this.State;
    }

    private static string GetName(MiniGameDefinition definition) => $"{definition.Name} {definition.GameLevel}";

    private bool IsInside(BotTestParticipant guest)
        => guest.Bot is { } bot && (ReferenceEquals(bot.CurrentMiniGame, this._context) || ReferenceEquals(bot.CurrentMap, this._context.Map));

    private bool LookBack(bool hasEnded)
    {
        if (this.Guests.Select(guest => guest.Bot).FirstOrDefault(bot => bot is not null) is not { } witness)
        {
            return hasEnded;
        }

        if (!hasEnded)
        {
            this._world.PartLog.Fail(this._part, witness, "An event didn't end in its time", $"{this._name}, {this._context.State}");
            return false;
        }

        if (this._start == 0)
        {
            if (this._hasEnoughGuests)
            {
                this._world.PartLog.Fail(this._part, witness, "An event closed without a game", this._name);
            }

            return false;
        }

        var isEverybodyOut = true;
        foreach (var guest in this.Guests.Where(guest => guest.Bot is not null))
        {
            if (this.IsInside(guest))
            {
                isEverybodyOut = false;
                this._world.PartLog.Fail(this._part, guest.Bot!, "A bot is still inside after the end of an event", this._name);
            }
            else
            {
                this._world.PartLog.Work(this._part, guest.CharacterName);
            }
        }

        return isEverybodyOut;
    }
}
