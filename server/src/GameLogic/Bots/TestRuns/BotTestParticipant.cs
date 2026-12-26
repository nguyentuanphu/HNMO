// <copyright file="BotTestParticipant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Diagnostics;
using System.Threading;
using HNMO.GameLogic.Attributes;
using HNMO.Pathfinding;
using HNMO.Persistence;

/// <summary>
/// One bot of a test run, from its start to the end of the run. When it has to log in again, it stays the same one here.
/// </summary>
public sealed class BotTestParticipant
{
    /// <summary>How far a bot may move and still count as standing at the same place.</summary>
    private const int SamePlace = 3;

    private readonly HashSet<Guid> _firstItems = [];
    private readonly List<(int Level, TimeSpan After)> _levels = [];
    private BotTestSample? _latest;
    private long _experience;
    private long _lastExperience;
    private int _deaths;
    private int _firstKills = -1;
    private bool _wasInEvent;
    private bool _isInParty;
    private (short Map, Point Place, long Experience, int Kills) _lastProgress;
    private long _lastProgressTimestamp = Stopwatch.GetTimestamp();
    private bool _isStandingReported;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestParticipant"/> class.
    /// </summary>
    /// <param name="className">The name of its class.</param>
    internal BotTestParticipant(string className) => this.ClassName = className;

    /// <summary>Gets the name of the character.</summary>
    public string CharacterName { get; internal set; } = string.Empty;

    /// <summary>Gets the name of the class it started with.</summary>
    public string ClassName { get; }

    /// <summary>Gets how far it is now, or was at the end.</summary>
    public BotTestSample? Latest => Volatile.Read(ref this._latest);

    /// <summary>Gets or sets the login name.</summary>
    internal string LoginName { get; set; } = string.Empty;

    /// <summary>Gets the bot which plays the character now.</summary>
    internal BotPlayer? Bot { get; private set; }

    /// <summary>Gets or sets when something is tried with it again, as time since the start of the run.</summary>
    internal TimeSpan NextTry { get; set; }

    /// <summary>Gets or sets when its last fight in pairs ended, as a timestamp.</summary>
    internal long LastFight { get; set; }

    /// <summary>Gets the quests which were tried with it.</summary>
    internal HashSet<Guid> TriedQuests { get; } = [];

    /// <summary>
    /// Takes over the bot which plays the character from now on.
    /// </summary>
    /// <param name="bot">The bot; <c>null</c> at the end of the run.</param>
    internal void Watch(BotPlayer? bot)
    {
        var isFirst = this.Bot is null && this._latest is null;
        this.Bot = bot;
        if (bot is null)
        {
            return;
        }

        this._lastExperience = GetExperience(bot);
        this._isInParty = false;
        bot.Died += (_, _) => Interlocked.Increment(ref this._deaths);
        if (isFirst)
        {
            this._firstItems.UnionWith(bot.SelectedCharacter?.Inventory is { } inventory && CopyItems(inventory) is { } items ? items.Select(item => item.GetId()) : []);
        }
    }

    /// <summary>
    /// Takes one look at the bot.
    /// </summary>
    /// <param name="world">Its world.</param>
    /// <param name="elapsed">How long the run took so far.</param>
    internal void Look(BotTestWorld world, TimeSpan elapsed)
    {
        if (this.Bot is not { SelectedCharacter: { Inventory: { } inventory }, Attributes: { } attributes } bot)
        {
            return;
        }

        if (CopyItems(inventory) is not { } items)
        {
            return;
        }

        var experience = GetExperience(bot);
        var resets = (int)attributes[Stats.Resets];
        if (this._latest is { } before && resets > before.Resets)
        {
            this._experience += experience;
        }
        else
        {
            // A death takes some of it, that isn't gained.
            this._experience += Math.Max(0, experience - this._lastExperience);
        }

        this._lastExperience = experience;
        this.KeepLevel(resets > (this._latest?.Resets ?? resets) ? int.MaxValue : (int)attributes[Stats.Level], elapsed);
        var kills = world.Kills.GetKills(this.CharacterName);
        Volatile.Write(ref this._latest, new BotTestSample(
            elapsed,
            (int)attributes[Stats.Level],
            resets,
            this._experience,
            kills,
            bot.Money,
            items.Count(item => item.ItemSlot > InventoryConstants.LastEquippableItemSlotIndex),
            items.Count(item => !this._firstItems.Contains(item.GetId())),
            Volatile.Read(ref this._deaths),
            bot.CurrentMap?.Definition.Name.ToString() ?? string.Empty,
            bot.Position.X,
            bot.Position.Y,
            !bot.IsAlive ? BotTestActivity.Dead
                : DateTime.UtcNow - bot.LastAttackUtc < TimeSpan.FromSeconds(2) ? BotTestActivity.Fighting
                : bot.IsWalking ? BotTestActivity.Walking
                : BotTestActivity.Standing)
        {
            MapNumber = bot.CurrentMap?.Definition.Number ?? -1,
        });
        this._wasInEvent |= bot.CurrentMiniGame is not null;
        if (this._firstKills < 0 && kills > 0)
        {
            this._firstKills = kills;
            world.PartLog.Work(BotTestParts.Hunt, this.CharacterName);
        }

        var isInParty = bot.Party is { PartyList.Count: > 1 };
        if (isInParty && !this._isInParty)
        {
            world.PartLog.Work(BotTestParts.Groups, this.CharacterName);
        }

        this._isInParty = isInParty;
        if (world.Parts.HasFlag(BotTestParts.Hunt))
        {
            this.LookForProgress(world, bot, kills);
        }
    }

    /// <summary>
    /// Writes down when the bot never killed a monster, unless it was in an event and got experience there.
    /// </summary>
    /// <param name="world">Its world.</param>
    internal void LookBack(BotTestWorld world)
    {
        // In an event the monsters can all fall to the others of the group; the experience shows that it took part.
        if (this._firstKills < 0 && !(this._wasInEvent && this._experience > 0) && this.Bot is { } bot)
        {
            world.PartLog.Fail(BotTestParts.Hunt, bot, "It killed no monster in the whole run", this.ClassName);
        }
    }

    /// <summary>
    /// Gets when the bot reached a level, from the start of the run on.
    /// </summary>
    /// <param name="level">The level.</param>
    /// <returns>The time; <see langword="null"/>, if it hasn't reached it. A bot which made a reset has reached every level.</returns>
    internal TimeSpan? GetTimeTo(int level)
    {
        lock (this._levels)
        {
            return this._levels.Where(reached => reached.Level >= level).Select(reached => (TimeSpan?)reached.After).FirstOrDefault();
        }
    }

    /// <summary>
    /// Copies the list of items while the bot plays on; it can change in the middle of the copy.
    /// </summary>
    /// <returns>The items; <c>null</c> when it changed each time, then the next look will do.</returns>
    internal static List<Item>? CopyItems(ItemStorage storage)
    {
        for (var i = 0; i < 5; i++)
        {
            try
            {
                // When it got shorter in between, the copy has an empty place.
                var items = storage.Items.ToList();
                if (!items.Contains(null!))
                {
                    return items;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IndexOutOfRangeException or ArgumentException)
            {
                // Something was picked up or sold just now. When it got longer in between, the copy has no room for all.
            }
        }

        return null;
    }

    private static long GetExperience(BotPlayer bot)
        => bot.SelectedCharacter is { } character ? character.Experience + character.MasterExperience : 0;

    /// <summary>A bot which neither moves nor kills anything for long got stuck; it is written down once for each place.</summary>
    private void KeepLevel(int level, TimeSpan elapsed)
    {
        lock (this._levels)
        {
            if (this._levels.Count == 0 || this._levels[^1].Level < level)
            {
                this._levels.Add((level, elapsed));
            }
        }
    }

    private void LookForProgress(BotTestWorld world, BotPlayer bot, int kills)
    {
        var last = this._lastProgress;
        var map = bot.CurrentMap?.Definition.Number ?? -1;
        if (bot.IsPaused || bot.CurrentMiniGame is not null || map != last.Map || kills != last.Kills || this._experience != last.Experience
            || bot.Position.EuclideanDistanceTo(last.Place) > SamePlace)
        {
            this._lastProgress = (map, bot.Position, this._experience, kills);
            this._lastProgressTimestamp = Stopwatch.GetTimestamp();
            this._isStandingReported = false;
            return;
        }

        var patience = TimeSpan.FromSeconds(Math.Max(60, 300 / world.Speed));
        if (!this._isStandingReported && Stopwatch.GetElapsedTime(this._lastProgressTimestamp) > patience)
        {
            this._isStandingReported = true;
            world.PartLog.Fail(
                BotTestParts.Hunt,
                bot,
                "It stands at the same place and does nothing",
                $"{(bot.IsAlive ? "alive" : "dead")}, {bot.PlayerState.CurrentState}, at {bot.Position.X}, {bot.Position.Y}, for {patience.TotalSeconds:0} s");
        }
    }
}
