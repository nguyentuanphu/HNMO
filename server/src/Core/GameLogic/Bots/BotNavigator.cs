// <copyright file="BotNavigator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.Pathfinding;

/// <summary>Decides where a bot hunts, and brings it there. What it does there is decided by <see cref="OfflinePlayerMuHelper"/>.</summary>
/// <remarks>
/// Unconfirmed: how a map and a spot are selected among good ones; that a spot which was left isn't taken again for 10 minutes, and a map
/// which couldn't be reached neither; that a member of a party stays within 8 tiles of the leader.
/// Unconfirmed: it looks for new points, classes, skills and items every 30 seconds.
/// </remarks>
/// <param name="bot">The bot.</param>
public sealed class BotNavigator(BotPlayer bot) : IAsyncDisposable
{
    private const int ArrivalDistance = 3;
    private const int MaximumFailedTravels = 3;
    private const int PlaceAttempts = 10;
    private const int KillsUntilRetreat = 2;
    private const int RetreatDistance = 30;
    private const int TalkDistance = 2 * ArrivalDistance;
    private const int ShortestResetDelay = 60;
    private const int LongestResetDelay = 600;

    private static readonly TimeSpan ShortestFirstDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan DecisionInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MapInterval = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan BarrenTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan AvoidTime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan YieldCooldown = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan FollowCooldown = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SpotCooldown = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TravelCooldown = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan NewWayTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan StuckTimeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan UnreachableTime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LongestErrand = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RevengeTime = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan KillMemory = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RetreatTime = TimeSpan.FromMinutes(10);

    private readonly Dictionary<object, DateTime> _avoided = [];
    private readonly Queue<DateTime> _kills = new();
    private readonly WarpAction _warp = new();
    private readonly WarpGateAction _gate = new();
    private readonly BotErrands _errands = new(bot);
    private readonly TalkNpcAction _talk = new();
    private readonly Dictionary<ILocateable, DateTime> _unreachable = [];
    private PeriodicWork? _work;
    private DateTime _nextDecision;
    private DateTime _nextMapChoice;
    private DateTime _nextSpotChoice;
    private DateTime _nextYield;
    private DateTime _nextFollow;
    private DateTime _nextTravel;
    private DateTime _nextProgress;
    private DateTime? _resetTime;
    private DateTime _lastContact;
    private DateTime _lastProgress;
    private DateTime _lastNewWay;
    private volatile bool _beginsAnew;
    private volatile Place? _deathSite;
    private volatile Place? _dangerZone;
    private volatile bool _isTalking;
    private Errand? _errand;
    private MiniGameContext? _miniGame;
    private ILocateable? _miniGameTarget;
    private GameMapDefinition? _targetMap;
    private EnterGate? _targetGate;
    private int _failedTravels;
    private bool _hasArrived;
    private Point _lastPosition;
    private Point? _destination;
    private IReadOnlyList<WalkingStep> _way = [];

    private enum ErrandState
    {
        OnTheWay,
        AtWork,
        Done,
    }

    /// <summary>Gets where the bot hunts, or where it goes to hunt.</summary>
    public HuntingSpot? Spot { get; private set; }

    /// <summary>Gets a value indicating whether the bot has something else to do than to hunt, so that it goes with nobody.</summary>
    internal bool IsBusy => this._errand is not null || this._deathSite is not null || bot.CurrentMiniGame is not null;

    private DateTime Now => bot.GameContext.Clock.UtcNow;

    private int Range => Math.Max(1, bot.MuHelperSettings?.HuntingRange ?? 1);

    /// <summary>Begins after two to three and a half seconds, so that bots which come together don't search their ways at the same time.</summary>
    public void Start()
    {
        TimeSpan? first = ShortestFirstDelay + TimeSpan.FromMilliseconds(bot.Random.NextInt(0, 1500));
        this._work ??= new(
            bot.GameContext.Clock,
            bot.Logger,
            () =>
            {
                var result = first ?? PollInterval;
                first = null;
                return result;
            },
            this.PollAsync);
        this._work.Start();
    }

    /// <summary>A player has killed the bot. It goes back there, but not after the second time within half an hour.</summary>
    /// <param name="map">The map.</param>
    /// <param name="position">The place.</param>
    /// <remarks>Unconfirmed: the zone to keep away from is around the last death.</remarks>
    public void OnKilledByPlayer(GameMapDefinition map, Point position)
    {
        var now = this.Now;
        lock (this._kills)
        {
            this._kills.Enqueue(now);
            while (now - this._kills.Peek() > KillMemory)
            {
                this._kills.Dequeue();
            }

            var isTooDangerous = this._kills.Count >= KillsUntilRetreat;
            this._dangerZone = isTooDangerous ? new(map, position, now + RetreatTime) : this._dangerZone;
            this._deathSite = isTooDangerous ? null : new(map, position, now + RevengeTime);
        }
    }

    /// <summary>The bot isn't as strong as before, so it chooses its map again.</summary>
    public void BeginAnew() => this._beginsAnew = true;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (this._work is { } work)
        {
            work.Stop();
#pragma warning disable VSTHRD003 // It ends without the caller.
            await work.End.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }

        this.SetSpot(null);
    }

    private static TileArea GetArea(byte x1, byte y1, byte x2, byte y2) => new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));

    private async ValueTask PollAsync()
    {
        if (!bot.IsAlive)
        {
            this.StopWay();
            return;
        }

        if (bot.PlayerState.CurrentState == PlayerState.ChangingMap)
        {
            // There is no client which has to load the map.
            await bot.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            this.StopWay();
        }

        if (bot.PlayerState.CurrentState != PlayerState.EnteredWorld || bot.CurrentMap is not { } map)
        {
            return;
        }

        if (this.Now >= this._nextDecision)
        {
            this._nextDecision = this.Now + DecisionInterval;
            await this.DecideAsync(map).ConfigureAwait(false);
        }

        if (this._destination is { } destination && bot.CurrentMap == map)
        {
            await this.WalkAsync(map, destination).ConfigureAwait(false);
        }
    }

    private async ValueTask DecideAsync(GameMap map)
    {
        if (this._beginsAnew)
        {
            this._beginsAnew = false;
            this._deathSite = null;
            this._targetMap = null;
            this.LeaveSpot();
            this._nextMapChoice = this.Now;
        }

        if (bot.CurrentMiniGame is { } game)
        {
            this.Play(game, map);
            return;
        }

        if (this._miniGame is not null)
        {
            this._miniGame = null;
            bot.SetObjective(null);
            this.EndErrand();
        }

        this.CheckProgress();
        if (await this.RunErrandAsync(map).ConfigureAwait(false) || await this.GoBackToDeathSiteAsync(map).ConfigureAwait(false) || await this.FollowLeaderAsync(map).ConfigureAwait(false))
        {
            return;
        }

        if (this.Now >= this._nextMapChoice)
        {
            this._nextMapChoice = this.Now + MapInterval;
            this.ChooseMap(map);
        }

        if (this._targetMap is { } target && target != map.Definition)
        {
            await this.TravelAsync(map, target).ConfigureAwait(false);
            return;
        }

        if (this.Spot is not null && !this.IsStillGood(map))
        {
            this.LeaveSpot();
            this._nextSpotChoice = this.Now;
        }

        if (this.Spot is null && this.Now >= this._nextSpotChoice)
        {
            this._nextSpotChoice = this.Now + SpotCooldown;
            this.ChooseSpot(map);
        }
    }

    /// <summary>Resets some minutes after that's possible, and looks for other progress.</summary>
    private void CheckProgress()
    {
        if (this.Now >= this._nextProgress)
        {
            this._nextProgress = this.Now + ProgressInterval;
            BotSkillProgressionPlugIn.CatchUpPendingProgress(bot);
        }

        if (!BotResetHandler.IsResetDue(bot))
        {
            this._resetTime = null;
        }
        else if (this._resetTime is not { } time)
        {
            this._resetTime = this.Now + TimeSpan.FromSeconds(bot.Random.NextInt(ShortestResetDelay, LongestResetDelay + 1));
        }
        else if (this.Now >= time)
        {
            this._resetTime = null;
            bot.AddPendingAction(async () => await BotResetHandler.TryResetAsync(bot).ConfigureAwait(false));
        }
        else
        {
            // It waits.
        }
    }

    /// <summary>Takes part in a mini game.</summary>
    private void Play(MiniGameContext game, GameMap map)
    {
        if (this._miniGame != game)
        {
            this._miniGame = game;
            this._errand = null;
            this._deathSite = null;
            this._targetMap = null;
            this._targetGate = null;
            this._unreachable.Clear();
            this.LeaveSpot();
            bot.MoveHuntingOrigin(bot.Position);
        }

        var plan = BotMiniGameTactics.Decide(bot, game, this.Range, x => this._unreachable.TryGetValue(x, out var end) && this.Now < end);
        bot.SetObjective(plan.Place is null ? plan.Target : null);
        if (plan.Partner is { } partner && MovementHandler.GetDistance(bot.Position, partner.Position) <= TalkDistance)
        {
            this.StopWay();
            this.TalkTo(partner);
            return;
        }

        if (plan.Place is { } center
            && (this._destination is not { } destination || MovementHandler.GetDistance(destination, center) > ArrivalDistance)
            && this.FindPlaceNear(map, center) is { } place)
        {
            this._miniGameTarget = plan.Goal;
            bot.MoveHuntingOrigin(place);
            this.GoTo(place);
        }
    }

    private void TalkTo(NonPlayerCharacter partner)
    {
        if (this._isTalking)
        {
            return;
        }

        this._isTalking = true;
        bot.AddPendingAction(async () =>
        {
            try
            {
                await this._talk.TalkToNpcAsync(bot, partner).ConfigureAwait(false);
            }
            finally
            {
                this._isTalking = false;
            }
        });
    }

    /// <summary>Goes to an NPC if there is something to do.</summary>
    private async ValueTask<bool> RunErrandAsync(GameMap map)
    {
        if (this._errand is null && await this._errands.ChooseAsync(this.IsMapAllowed).ConfigureAwait(false) is var (kind, town, helper))
        {
            this.LeaveSpot();
            this._targetGate = null;
            this._errand = new(kind, town, helper, this.Now + LongestErrand);
            this._failedTravels = 0;
        }

        if (this._errand is not { } errand)
        {
            return false;
        }

        if (errand.State == ErrandState.AtWork)
        {
            return true;
        }

        if (errand.State == ErrandState.Done
            || this.Now >= errand.End || (errand.Map != map.Definition && !this.IsMapAllowed(errand.Map)))
        {
            this.EndErrand();
            return false;
        }

        if (errand.Map != map.Definition)
        {
            await this.TravelAsync(map, errand.Map).ConfigureAwait(false);
            return true;
        }

        this._targetGate = null;
        if (map.GetObjects().OfType<NonPlayerCharacter>().Where(x => x.Definition == errand.Npc).MinBy(x => MovementHandler.GetDistance(bot.Position, x.Position)) is not { } npc)
        {
            this.EndErrand();
            return false;
        }

        if (MovementHandler.GetDistance(bot.Position, npc.Position) <= TalkDistance)
        {
            this.StopWay();
            errand.State = ErrandState.AtWork;
            bot.AddPendingAction(async () =>
            {
                try
                {
                    await errand.Kind.PerformAsync(bot, npc).ConfigureAwait(false);
                }
                finally
                {
                    errand.State = ErrandState.Done;
                }
            });
        }
        else if (this._destination is null && this.FindPlaceNear(map, npc.Position) is { } place)
        {
            bot.MoveHuntingOrigin(place);
            this.GoTo(place);
        }
        else
        {
            // It's on its way.
        }

        return true;
    }

    /// <summary>After an errand it looks again for the best map.</summary>
    private void EndErrand()
    {
        this._errand = null;
        this._targetMap = null;
        this.LeaveSpot();
        this._nextMapChoice = this.Now;
    }

    /// <summary>Goes to the place where a player has killed the bot.</summary>
    /// <returns><c>false</c> if there is none any more.</returns>
    private async ValueTask<bool> GoBackToDeathSiteAsync(GameMap map)
    {
        if (this._deathSite is not { } site)
        {
            return false;
        }

        if (this.Now >= site.End
            || !this.IsMapAllowed(site.Map)
            || (map.Definition == site.Map && MovementHandler.GetDistance(bot.Position, site.Position) <= ArrivalDistance))
        {
            this._deathSite = null;
            this.LeaveSpot();
            this._nextMapChoice = this.Now + MapInterval;
            this._targetMap = map.Definition;
            return false;
        }

        this.SetSpot(null);
        if (map.Definition != site.Map)
        {
            await this.TravelAsync(map, site.Map).ConfigureAwait(false);
        }
        else if (this._destination != site.Position)
        {
            this._targetGate = null;
            bot.MoveHuntingOrigin(site.Position);
            this.GoTo(site.Position);
        }
        else
        {
            // It's on its way.
        }

        return true;
    }

    private bool IsDangerous(GameMap map, Point place)
        => this._dangerZone is { } zone && this.Now < zone.End && zone.Map == map.Definition && MovementHandler.GetDistance(place, zone.Position) <= RetreatDistance;

    /// <summary>Stays near the leader of the party.</summary>
    /// <returns><c>false</c> if there is nobody to follow.</returns>
    private async ValueTask<bool> FollowLeaderAsync(GameMap map)
    {
        if (bot.MuHelperSettings?.SupportParty is not true || bot.Party?.PartyMaster is not { IsConnected: true, CurrentMap: { } leaderMap } leader || leader == bot)
        {
            return false;
        }

        if (leaderMap.Definition != map.Definition && !this.IsMapAllowed(leaderMap.Definition))
        {
            return false;
        }

        this.SetSpot(null);
        this._targetMap = null;
        this._nextMapChoice = this.Now;
        if (leaderMap.Definition != map.Definition)
        {
            if (this.Now >= this._nextFollow || this._targetGate is not null)
            {
                this._nextFollow = this.Now + FollowCooldown;
                await this.TravelAsync(map, leaderMap.Definition).ConfigureAwait(false);
            }

            return true;
        }

        this._targetGate = null;
        if (leaderMap != map || MovementHandler.GetDistance(bot.Position, leader.Position) <= this.Range)
        {
            if (this._destination is not null)
            {
                this.StopWay();
            }

            bot.MoveHuntingOrigin(leaderMap == map ? leader.Position : bot.Position);
            return true;
        }

        if (leader is Player leaderPlayer && !BotFairnessRules.IsBot(leaderPlayer) && MovementHandler.GetDistance(bot.Position, leader.Position) <= OfflineParty.PartyAssistMaxDistance)
        {
            bot.MoveHuntingOrigin(leader.Position);
        }

        if (this.Now >= this._nextFollow && (this._destination is not { } destination || MovementHandler.GetDistance(destination, leader.Position) > ArrivalDistance))
        {
            this.GoTo(this.FindPlaceNear(map, leader.Position) ?? leader.Position);
        }

        return true;
    }

    private bool IsMapAllowed(GameMapDefinition map) => BotFeaturePlugIn.GetConfiguration(bot.GameContext)?.IsMapForbidden(map) is not true && !this.IsAvoided(map);

    private bool IsAvoided(object what) => this._avoided.TryGetValue(what, out var end) && this.Now < end;

    private void Avoid(object what)
    {
        foreach (var old in this._avoided.Where(x => x.Value <= this.Now).Select(x => x.Key).ToList())
        {
            this._avoided.Remove(old);
        }

        this._avoided[what] = this.Now + AvoidTime;
    }

    private IReadOnlyList<HuntingSpot> FindSpots(GameMapDefinition map) => [.. HuntingSpot.Find(bot, map).Where(x => !this.IsAvoided(x.Area))];

    /// <summary>Selects the map for the next minutes. It stays where it is as long as no other map is much better.</summary>
    private void ChooseMap(GameMap current)
    {
        var steps = MapRoutes.FindFirstSteps(bot, this.IsMapAllowed);
        var spots = steps.Keys.SelectMany(this.FindSpots).ToList();
        if (this.IsMapAllowed(current.Definition))
        {
            spots.AddRange(this.FindSpots(current.Definition));
        }

        var maps = HuntingSpot.SelectBest(spots).Select(x => x.Map).Distinct().ToList();
        this._targetMap = maps.Count == 0 ? null
            : maps.Contains(current.Definition) ? current.Definition
            : this._targetMap is { } known && maps.Contains(known) ? known
            : maps[bot.Random.NextInt(0, maps.Count)];
        this._failedTravels = 0;
    }

    /// <summary>Takes the next step to another map.</summary>
    private async ValueTask TravelAsync(GameMap map, GameMapDefinition target)
    {
        this.SetSpot(null);
        if (this._targetGate is { } gate && map.Definition.EnterGates.Contains(gate))
        {
            if (this._destination is not null)
            {
                return;
            }

            this._targetGate = null;
            await this._gate.EnterGateAsync(bot, gate).ConfigureAwait(false);
            await this.ArriveAsync(map, target).ConfigureAwait(false);
            return;
        }

        this._targetGate = null;
        if (this.Now < this._nextTravel)
        {
            return;
        }

        this._nextTravel = this.Now + TravelCooldown;
        this.StopWay();
        if (!MapRoutes.FindFirstSteps(bot, this.IsMapAllowed).TryGetValue(target, out var step))
        {
            this.OnTravelFailed(target);
        }
        else if (step.Warp is { } warp)
        {
            await this._warp.WarpToAsync(bot, warp).ConfigureAwait(false);
            await this.ArriveAsync(map, target).ConfigureAwait(false);
        }
        else if (step.Gate is { } next && map.Terrain.RandomWalkableCoordinate(GetArea(next.X1, next.Y1, next.X2, next.Y2), bot.Random) is { } place)
        {
            this._targetGate = next;
            this.GoTo(place);
        }
        else
        {
            this.OnTravelFailed(target);
        }
    }

    private async ValueTask ArriveAsync(GameMap before, GameMapDefinition target)
    {
        await bot.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        if (bot.CurrentMap == before)
        {
            this.OnTravelFailed(target);
            return;
        }

        this._failedTravels = 0;
        this._nextTravel = this.Now;
        bot.MoveHuntingOrigin(bot.Position);
    }

    private void OnTravelFailed(GameMapDefinition target)
    {
        this.StopWay();
        if (++this._failedTravels >= MaximumFailedTravels)
        {
            this._failedTravels = 0;
            this.Avoid(target);
            this._targetMap = null;
            this._nextMapChoice = this.Now;
        }
    }

    private void ChooseSpot(GameMap map)
    {
        var occupancy = HuntingSpotOccupancy.For(bot.GameContext);
        var spots = HuntingSpot.SelectBest(this.FindSpots(map.Definition)).ToList();
        while (spots.Count > 0)
        {
            var weights = spots.Select(x => occupancy.GetWeight(x, bot)).ToList();
            var draw = bot.Random.NextDouble() * weights.Sum();
            var index = 0;
            while (index < spots.Count - 1 && draw >= weights[index])
            {
                draw -= weights[index++];
            }

            var spot = spots[index];
            spots.RemoveAt(index);
            if (this.FindPlace(map, spot) is { } place)
            {
                this.SetSpot(spot);
                this._lastContact = this.Now;
                this._hasArrived = false;
                bot.MoveHuntingOrigin(place);
                this.GoTo(place);
                return;
            }
        }
    }

    /// <summary>Finds a tile of a spot from which the bot can hunt, and where no player hunts.</summary>
    private Point? FindPlace(GameMap map, HuntingSpot spot)
    {
        for (var i = 0; i < PlaceAttempts; i++)
        {
            if (map.Terrain.RandomWalkableCoordinate(GetArea(spot.Area.X1, spot.Area.Y1, spot.Area.X2, spot.Area.Y2), bot.Random) is not { } place)
            {
                return null;
            }

            if (!map.Terrain.IsSafe(place) && !this.IsDangerous(map, place) && !this.HasToYield(map, place))
            {
                return place;
            }
        }

        return null;
    }

    private Point? FindPlaceNear(GameMap map, Point center)
        => map.Terrain.RandomWalkableCoordinate(TileArea.Around(center, ArrivalDistance), bot.Random);

    /// <summary>Determines whether a player hunts around a place, to whom bots leave it.</summary>
    private bool HasToYield(GameMap map, Point place)
        => BotFairnessRules.ShouldYieldHuntingSpotsToHumans(bot.GameContext)
            && !map.Terrain.IsSafe(place)
            && map.GetAttackablesInRange(place, 4 * this.Range).OfType<Player>().Any(x => x is { IsAlive: true, IsTemplatePlayer: false }
                && !BotFairnessRules.IsBot(x)
                && !(bot.Party is { } party && party == x.Party)
                && MovementHandler.GetDistance(place, x.Position) <= 2 * this.Range
                && !map.Terrain.IsSafe(x.Position));

    private bool IsStillGood(GameMap map)
    {
        var now = this.Now;
        if (this.Spot!.Map != map.Definition || this.IsDangerous(map, bot.HuntingOrigin))
        {
            return false;
        }

        if (this._destination is null && !this._hasArrived)
        {
            this._hasArrived = true;
            this._lastContact = now;
        }

        if (!this._hasArrived)
        {
            return true;
        }

        if (now >= this._nextYield && this.HasToYield(map, bot.Position))
        {
            this._nextYield = now + YieldCooldown;
            this.Avoid(this.Spot.Area);
            return false;
        }

        if (MovementHandler.GetDistance(bot.Position, bot.HuntingOrigin) > 2 * this.Range)
        {
            // It has died, or something else has brought it away.
            this._hasArrived = false;
            this.GoTo(bot.HuntingOrigin);
            return true;
        }

        if (map.GetAttackablesInRange(bot.HuntingOrigin, 2 * this.Range).OfType<Monster>().Any(x => x is { IsAlive: true, Definition.ObjectKind: NpcObjectKind.Monster }
            && MovementHandler.GetDistance(bot.HuntingOrigin, x.Position) <= this.Range
            && CombatHandler.IsSafeTarget(bot, x.Definition)))
        {
            this._lastContact = now;
        }
        else if (now - this._lastContact >= BarrenTimeout)
        {
            this.Avoid(this.Spot.Area);
            return false;
        }

        return true;
    }

    private void SetSpot(HuntingSpot? spot)
    {
        if (this.Spot != spot)
        {
            this.Spot = spot;
            HuntingSpotOccupancy.For(bot.GameContext).Set(bot, spot);
        }
    }

    private void LeaveSpot()
    {
        this.SetSpot(null);
        this.StopWay();
    }

    private void GoTo(Point place)
    {
        this._destination = place;
        this._way = [];
        this._lastPosition = bot.Position;
        this._lastProgress = this._lastNewWay = this.Now;
    }

    private void StopWay()
    {
        this._destination = null;
        this._way = [];
    }

    /// <summary>Goes on towards the destination.</summary>
    private async ValueTask WalkAsync(GameMap map, Point destination)
    {
        var now = this.Now;
        var position = bot.Position;
        if (position == destination || (this._targetGate is null && MovementHandler.GetDistance(position, destination) <= ArrivalDistance))
        {
            this.StopWay();
            return;
        }

        if (position != this._lastPosition)
        {
            this._lastPosition = position;
            this._lastProgress = this._lastNewWay = now;
        }
        else if (now - this._lastProgress >= StuckTimeout)
        {
            this.OnStuck();
            return;
        }
        else if (now - this._lastNewWay >= NewWayTimeout)
        {
            this._way = [];
            this._lastNewWay = now;
        }

        if (bot.IsWalking)
        {
            return;
        }

        var begin = this._way.TakeWhile(x => x.From != position).Count();
        if (begin == this._way.Count)
        {
            begin = 0;
            this._way = PathFinderPool.FindWayAcrossMap(map.Terrain, position, destination);
        }

        var steps = this._way.Skip(begin).Take(Walker.MaximumSteps).ToArray();
        if (steps.Length == 0)
        {
            this.OnStuck();
            return;
        }

        await bot.WalkToAsync(steps[^1].To, steps).ConfigureAwait(false);
    }

    /// <summary>Gives up the destination.</summary>
    private void OnStuck()
    {
        this.StopWay();
        if (this._targetGate is not null)
        {
            this._targetGate = null;
            this.OnTravelFailed(this._errand?.Map ?? this._targetMap ?? bot.Party?.PartyMaster?.CurrentMap?.Definition ?? bot.CurrentMap!.Definition);
        }
        else if (this._miniGame is not null)
        {
            if (this._miniGameTarget is { } target)
            {
                this._unreachable[target] = this.Now + UnreachableTime;
            }
        }
        else if (this._errand is not null)
        {
            // It looks for another place near the NPC.
        }
        else if (this._deathSite is not null)
        {
            this._deathSite = null;
        }
        else if (this.Spot is { } spot)
        {
            this.Avoid(spot.Area);
            this.SetSpot(null);
        }
        else
        {
            // The leader of the party can't be reached now.
            this._nextFollow = this.Now + FollowCooldown;
        }
    }

    private sealed record Place(GameMapDefinition Map, Point Position, DateTime End);

    private sealed class Errand(IBotErrand kind, GameMapDefinition map, MonsterDefinition npc, DateTime end)
    {
        private volatile ErrandState _state;

        public IBotErrand Kind { get; } = kind;

        public GameMapDefinition Map { get; } = map;

        public MonsterDefinition Npc { get; } = npc;

        public DateTime End { get; } = end;

        public ErrandState State
        {
            get => this._state;
            set => this._state = value;
        }
    }
}
