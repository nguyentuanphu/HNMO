// <copyright file="IllusionTempleGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>An Illusion Temple: two teams bring the relic to their storages.</summary>
/// <param name="definition">What it is.</param>
/// <param name="gameContext">The running game.</param>
/// <param name="random">The random source; by default the static one.</param>
/// <remarks>
/// A disconnected player who comes back keeps their team and skill points.
/// Nothing here keeps the teams from fighting during the preparation; only the barriers of the client do.
/// The doors of both places are closed in the terrain. They open when the battle begins, and the client opens its own ones by itself.
/// </remarks>
public class IllusionTempleGame(MiniGameDefinition definition, GameContext gameContext, IRandomizer? random = null) : HostedMiniGame(definition, gameContext)
{
    /// <summary>The number of the statue which has the relic.</summary>
    public const short StatueNumber = 380;

    /// <summary>The number of the storage of the allied forces.</summary>
    public const short AlliedStorageNumber = 383;

    /// <summary>The number of the storage of the forces of the illusion.</summary>
    public const short IllusionStorageNumber = 384;

    /// <summary>The most points for skills which a player can have.</summary>
    public const int MaximumSkillPoints = 90;

    /// <summary>How far away a target can be.</summary>
    public const double SkillRange = 6;

    private const short Protection = 210;
    private const short Restraint = 211;
    private const short Tracking = 212;
    private const short Weaken = 213;
    private const int StartSkillPoints = 10;
    private const int SkillPointsForPlayer = 1;
    private const int SkillPointsForMonster = 2;
    private const short FirstArenaMonster = 386;
    private const short LastArenaMonster = 399;
    private const int PointsToWin = 2;
    private const int PointsToEnd = 7;
    private const int HalfOfTheShield = 50;
    private const byte RelicGroup = 14;
    private const short RelicNumber = 64;
    private const short RewardMapNumber = 2;
    private const int DefaultWinnerZen = 300_000;

    private static readonly TimeSpan StatueDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SkillDuration = TimeSpan.FromSeconds(15);
    private static readonly Point[] StatuePlaces = [new(207, 47), new(134, 121)];

    private readonly IRandomizer _random = random ?? Rand.GetRandomizer();
    private readonly Lock _lock = new();
    private readonly Dictionary<Player, IllusionTempleTeam> _teams = [];
    private readonly Dictionary<Player, int> _skillPoints = [];
    private readonly Dictionary<Guid, (IllusionTempleTeam Team, int SkillPoints)> _disconnectedMembers = [];
    private readonly Dictionary<(Player Player, short Skill), MagicEffect> _effects = [];
    private readonly HashSet<Guid> _claimed = [];
    private readonly int[] _points = new int[2];
    private volatile bool _hasBattleBegun;
    private int _hasStatueRelic;
    private IReadOnlyList<Player>? _winners;

    /// <inheritdoc />
    public override bool AllowPlayerKilling => true;

    /// <inheritdoc />
    /// <remarks>A team has won, but only one player can be named, so it's the first one of it.</remarks>
    public override Player? Winner => Volatile.Read(ref this._winners)?.FirstOrDefault();

    /// <summary>Gets a value indicating whether the teams fight.</summary>
    public bool IsBattleRunning => this._hasBattleBegun && this.IsEventRunning;

    /// <inheritdoc />
    protected override TimeSpan PreparationDuration => TimeSpan.FromSeconds(20);

    private byte TempleNumber => this.Definition.GameLevel;

    /// <summary>Finds out which team is about to win.</summary>
    /// <param name="alliedPoints">The points of the allied forces.</param>
    /// <param name="illusionPoints">The points of the forces of the illusion.</param>
    /// <returns>The team; <c>null</c> without a lead, or if it has less than two points.</returns>
    public static IllusionTempleTeam? GetLeadingTeam(int alliedPoints, int illusionPoints)
        => Math.Max(alliedPoints, illusionPoints) < PointsToWin || alliedPoints == illusionPoints
            ? null
            : alliedPoints > illusionPoints ? IllusionTempleTeam.AlliedForces : IllusionTempleTeam.IllusionForces;

    /// <summary>Gets the points of a team.</summary>
    /// <param name="team">The team.</param>
    /// <returns>The points.</returns>
    public int GetPoints(IllusionTempleTeam team)
    {
        lock (this._lock)
        {
            return this._points[(int)team];
        }
    }

    /// <summary>Gets the team of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The team; <c>null</c> before the beginning or while disconnected.</returns>
    public IllusionTempleTeam? GetTeam(Player player)
    {
        lock (this._lock)
        {
            return this._teams.TryGetValue(player, out var team) ? team : null;
        }
    }

    /// <summary>Gets the points which a player has for skills.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The points.</returns>
    public int GetSkillPoints(Player player)
    {
        lock (this._lock)
        {
            return this._skillPoints.GetValueOrDefault(player);
        }
    }

    /// <summary>Takes the relic from the statue. The statue disappears then.</summary>
    /// <param name="player">The player. It's called in its turn of the persistence.</param>
    /// <param name="statue">The statue.</param>
    /// <returns><c>false</c> if the player gets nothing.</returns>
    /// <remarks>A player whose bag is full gets nothing, and the statue stays.</remarks>
    public async ValueTask<bool> TryTakeRelicAsync(Player player, NonPlayerCharacter statue)
    {
        if (!this.IsBattleRunning
            || player.CurrentMiniGame != this
            || this.GetTeam(player) is null
            || this.GameContext.Configuration.Items.FirstOrDefault(x => x is { Group: RelicGroup, Number: RelicNumber }) is not { } kind
            || Interlocked.Exchange(ref this._hasStatueRelic, 0) == 0)
        {
            return false;
        }

        var item = player.CreateStoredItem(new TemporaryItem { Definition = kind, Durability = 1 });
        if (player.Inventory is not { } inventory || inventory.CheckInvSpace(item) is null || !await inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            Interlocked.Exchange(ref this._hasStatueRelic, 1);
            player.ShowMessage(() => PlayerMessage.InventoryFull);
            return false;
        }

        player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
        ItemExpirySender.QueueItemExpiry(player, item);
        await this.Map.RemoveAsync(statue).ConfigureAwait(false);
        this.OnItemTaken(player, item);
        return true;
    }

    /// <summary>Brings the relic to a storage.</summary>
    /// <param name="player">The player. It's called in its turn of the persistence.</param>
    /// <param name="team">The team to which the storage belongs.</param>
    /// <returns><c>false</c> if the player has no relic, or if it's the storage of the others.</returns>
    public async ValueTask<bool> TryStoreRelicAsync(Player player, IllusionTempleTeam team)
    {
        if (!this.IsBattleRunning
            || player.CurrentMiniGame != this
            || this.GetTeam(player) != team
            || this.FindQuestItem(player) is not { } relic
            || !await player.TryUseUpAsync(relic).ConfigureAwait(false))
        {
            return false;
        }

        int points;
        lock (this._lock)
        {
            points = ++this._points[(int)team];
        }

        if (points >= PointsToEnd)
        {
            this.FinishEvent();
        }
        else
        {
            this.RunLater(StatueDelay, this.SpawnStatueAsync);
        }

        return true;
    }

    /// <summary>Uses one of the skills of the temple.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <param name="targetId">The number of the target, for the skills which have one.</param>
    /// <returns><c>false</c> if it's not possible. Then it costs nothing.</returns>
    /// <remarks>Only the player itself gets an answer.</remarks>
    public async ValueTask<bool> UseSkillAsync(Player player, short skillNumber, ushort targetId)
    {
        var target = this.FindTarget(player, skillNumber, targetId);
        if (target is null || !this.TryPay(player, skillNumber == Tracking ? 10 : 5))
        {
            player.Show<IIllusionTempleSkillUsageResultViewPlugin>(x => x.ShowSkillUsageResultAsync(false, (ushort)skillNumber, player.Id, targetId));
            return false;
        }

        player.Show<IIllusionTempleSkillUsageResultViewPlugin>(x => x.ShowSkillUsageResultAsync(true, (ushort)skillNumber, player.Id, target.Id));
        switch (skillNumber)
        {
            case Protection:
                await this.AddEffectAsync(target, Protection, new(Stats.DamageReceiveDecrement, new ConstantElement(0.5f, AggregateType.Multiplicate))).ConfigureAwait(false);
                break;
            case Restraint:
                await this.AddEffectAsync(target, Restraint, new(Stats.IsFrozen, new ConstantElement(1))).ConfigureAwait(false);
                break;
            case Tracking:
                await player.TeleportAsync(target.Position).ConfigureAwait(false);
                break;
            default:
                target.BurnShield(HalfOfTheShield);
                break;
        }

        return true;
    }

    /// <summary>Gives a winner its reward after the end, and brings the player away.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Also those who haven't won go away.</remarks>
    public async ValueTask ClaimRewardAsync(Player player)
    {
        if (player.CurrentMiniGame != this || Volatile.Read(ref this._winners) is not { } winners)
        {
            return;
        }

        bool isFirst;
        var characterId = GetKey(player);
        lock (this._lock)
        {
            isFirst = this._claimed.Add(characterId);
        }

        if (isFirst && winners.Contains(player))
        {
            var hasConfiguredNonXp = this.Definition.Rewards.Any(x => !IsExperience(x.RewardType));
            if (hasConfiguredNonXp)
            {
                await this.CreateRewards(winners).GiveAsync(player, 1, 0, x => !IsExperience(x)).ConfigureAwait(false);
            }
            else
            {
                await this.GiveDefaultWinnerPrizeAsync(player).ConfigureAwait(false);
            }
        }

        await this.TakeQuestItemsAsync(player, player.Position).ConfigureAwait(false);
        var gates = this.GameContext.Configuration.Maps.FirstOrDefault(x => x is { Number: RewardMapNumber, Discriminator: 0 })?.ExitGates.Where(x => x.IsSpawnGate).ToList();
        if (gates?.SelectRandom(this._random) is { } gate)
        {
            await player.WarpToAsync(gate).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    internal override bool IsQuestItem(Item item) => item.Definition is { Group: RelicGroup, Number: RelicNumber };

    /// <inheritdoc />
    internal override bool AreOpponents(Player attacker, Player target)
        => this.IsEventRunning && this.GetTeam(attacker) is { } own && this.GetTeam(target) is { } other && own != other;

    /// <inheritdoc />
    internal override ExitGate? GetReturnGate(Player player)
        => this.IsEventRunning && this.GetTeam(player) is { } team ? this.GetPlaces(team) : null;

    /// <inheritdoc />
    internal override void OnItemTaken(Player player, Item item)
    {
        if (this.IsEventRunning && this.IsQuestItem(item))
        {
            this.ShowGoldenMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.IllusionTempleRelicPickedUpFormat, player.Name));
            this.ShowToAll<IIllusionTempleHolyItemRelicsViewPlugIn>(x => x.ShowHolyItemRelicsAsync(player.Id, player.Name));
        }
    }

    /// <inheritdoc />
    internal override ValueTask OnLeftAsync(Player player, Point position) => this.LoseRelicAsync(player, position);

    /// <inheritdoc />
    protected override void OnPlayerArrived(Player player)
    {
        base.OnPlayerArrived(player);
        var key = GetKey(player);
        (IllusionTempleTeam Team, int SkillPoints) saved;
        lock (this._lock)
        {
            if (key == Guid.Empty || !this._disconnectedMembers.Remove(key, out saved))
            {
                return;
            }

            this._teams[player] = saved.Team;
            this._skillPoints[player] = saved.SkillPoints;
        }

        ShowSkillPoints(player, saved.SkillPoints);
    }

    /// <inheritdoc />
    protected override async ValueTask OnGameStartAsync(IReadOnlyCollection<Player> players)
    {
        await base.OnGameStartAsync(players).ConfigureAwait(false);
        var mixed = this.Mix(players);
        lock (this._lock)
        {
            for (var i = 0; i < mixed.Length; i++)
            {
                this._teams[mixed[i]] = (IllusionTempleTeam)(i % 2);
                this._skillPoints[mixed[i]] = StartSkillPoints;
            }
        }

        this.MakeParties(mixed);
        for (var i = 0; i < mixed.Length; i++)
        {
            var (player, places) = (mixed[i], this.GetPlaces((IllusionTempleTeam)(i % 2)));
            await this.RunLoggedAsync(() => player.MoveAsync(new((byte)(places.X1 + (i / 2)), places.Y1))).ConfigureAwait(false);
            ShowSkillPoints(player, StartSkillPoints);
        }

        this.ShowEventState(IllusionTempleEventStatus.Preparation);
        this.RunLater(this.PreparationDuration, this.BeginBattleAsync);
    }

    /// <inheritdoc />
    protected override async ValueTask OnKilledAsync(IAttackable killed, DeathInformation death)
    {
        await base.OnKilledAsync(killed, death).ConfigureAwait(false);
        var killer = death.Killer as Player ?? death.Killer.Owner as Player;
        if (killed is Player player)
        {
            await this.LoseRelicAsync(player, death.Position).ConfigureAwait(false);
            if (killer is not null && this.AreOpponents(killer, player))
            {
                this.AddSkillPoints(killer, SkillPointsForPlayer);
            }
        }
        else if (killer is not null && killed is AttackableNpcBase { Kind: not CombatantKind.SummonedMonster, Definition.Number: >= FirstArenaMonster and <= LastArenaMonster })
        {
            this.AddSkillPoints(killer, SkillPointsForMonster);
        }
    }

    /// <inheritdoc />
    protected override void OnPlayerRemoved(Player player)
    {
        base.OnPlayerRemoved(player);
        bool hadTeam;
        var key = GetKey(player);
        var canComeBack = this.CanComeBack(player);
        lock (this._lock)
        {
            hadTeam = this._teams.Remove(player, out var team);
            var hadPoints = this._skillPoints.Remove(player, out var points);
            if (canComeBack && hadTeam && key != Guid.Empty)
            {
                this._disconnectedMembers[key] = (team, hadPoints ? points : StartSkillPoints);
            }

            foreach (var effectKey in this._effects.Keys.Where(k => k.Player == player).ToList())
            {
                this._effects.Remove(effectKey);
            }
        }

        if (hadTeam)
        {
            player.Party?.Remove(player);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers)
    {
        var (allied, illusion) = (this.GetPoints(IllusionTempleTeam.AlliedForces), this.GetPoints(IllusionTempleTeam.IllusionForces));
        var leader = GetLeadingTeam(allied, illusion);
        var members = finishers.Select(x => (Player: x, Team: this.GetTeam(x))).Where(x => x.Team is not null).ToList();
        List<Player> winners = [.. members.Where(x => leader is not null && x.Team == leader).Select(x => x.Player)];
        var rewards = this.CreateRewards(winners);
        var rows = new List<(string Name, byte MapNumber, IllusionTempleTeam Team, byte CharacterClass, int AddedExperience)>();
        foreach (var (player, team) in members)
        {
            var experience = winners.Contains(player) ? await GiveExperienceAsync(rewards, player).ConfigureAwait(false) : 0;
            rows.Add((player.Name, (byte)this.Map.Definition.Number, team!.Value, player.SelectedCharacter?.CharacterClass?.Number ?? 0, experience));
        }

        Volatile.Write(ref this._winners, winners);
        this.ShowToAll<IIllusionTempleScoreTableViewPlugIn>(x => x.ShowScoreTableAsync((byte)allied, (byte)illusion, rows));
        this.ShowEventState(IllusionTempleEventStatus.Ended);
        foreach (var player in winners)
        {
            if (player.SelectedCharacter is not { } character)
            {
                continue;
            }

            await ExtraEventPrizesPlugIn.TryAwardAsync(
                player,
                ExtraEventPrizeKind.IllusionTemple,
                $"extraprize:IllusionTemple:{this.RefundInstanceId:N}:{character.Id:N}").ConfigureAwait(false);
        }
    }

    private static Guid GetKey(Player player) => player.SelectedCharacter?.Id ?? Guid.Empty;

    private static bool IsExperience(MiniGameRewardType type) => type is MiniGameRewardType.Experience or MiniGameRewardType.ExperiencePerRemainingSeconds;

    /// <summary>Gives the experience, and finds out how much it really was.</summary>
    private static ValueTask<int> GiveExperienceAsync(MiniGameRewards rewards, Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var before = GetExperience(player);
        await rewards.GiveAsync(player, 1, 0, IsExperience).ConfigureAwait(false);
        return (int)Math.Clamp(GetExperience(player) - before, 0, int.MaxValue);
    });

    private static long GetExperience(Player player) => player.SelectedCharacter is { } character ? character.Experience + character.MasterExperience : 0;

    private static void ShowSkillPoints(Player player, int points)
        => player.Show<IIllusionTempleSkillPointUpdateViewPlugin>(x => x.UpdateSkillPointsAsync((byte)points));

    private MiniGameRewards CreateRewards(IReadOnlyList<Player> winners)
        => new(this, this.GameContext, winners.FirstOrDefault(), this.RemainingTime, new HashSet<MonsterDefinition>(), random, winners);

    private async ValueTask GiveDefaultWinnerPrizeAsync(Player player)
    {
        await player.RunPersistenceExclusiveAsync(() =>
        {
            var paid = (int)Math.Clamp((long)player.MaximumMoney - player.Money, 0, DefaultWinnerZen);
            if (paid > 0 && !player.TryAddMoney(paid))
            {
                paid = 0;
            }

            if (paid < DefaultWinnerZen)
            {
                player.ShowMessage(() => PlayerMessage.AwardMoneyFailByFullInventory);
            }

            return default(ValueTask);
        }).ConfigureAwait(false);

        var candidates = this.GameContext.Configuration.Items
            .Where(i => i.IsActive && i.DropsFromMonsters && i.Group is <= 11 or 14)
            .ToList();
        if (candidates.Count == 0)
        {
            return;
        }

        var chosen = candidates[this._random.NextInt(0, candidates.Count)];
        var item = new TemporaryItem { Definition = chosen };
        item.Durability = item.IsStackable() ? 1 : Math.Max((byte)1, chosen.Durability);

        var stored = await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.Inventory is { } inventory && inventory.CheckInvSpace(item) is not null)
            {
                var created = player.CreateStoredItem(item);
                if (await inventory.AddItemAsync(created).ConfigureAwait(false))
                {
                    player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(created));
                    ItemExpirySender.QueueItemExpiry(player, created);
                    return true;
                }

                await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            }

            var keepResult = await this.GameContext.MiniGameRules.KeepRewardAsync(player, item, this.Definition.Type, MiniGameRewards.DaysInCase).ConfigureAwait(false);
            if (keepResult == RewardCaseResult.Uncertain)
            {
                this.Map.Logger.LogError("It's not certain whether the case for rewards of the player {Player} has the item {Item}.", player, item);
            }

            return keepResult != RewardCaseResult.Refused;
        }).ConfigureAwait(false);

        if (!stored)
        {
            var place = this.Map.Terrain.GetRandomCoordinate(player.Position, 1, this._random);
            await this.Map.TryAddDropAsync(new DroppedItem(item, place, this.Map, this.GameContext.Configuration.ItemDropDuration, [player], this.GameContext.Clock)).ConfigureAwait(false);
        }
    }

    /// <summary>Gets the area of a team. At the beginning its players stand in the first row; whoever has died comes back anywhere in it.</summary>
    private ExitGate GetPlaces(IllusionTempleTeam team) => team == IllusionTempleTeam.AlliedForces
        ? new() { Map = this.Map.Definition, X1 = 141, X2 = 146, Y1 = 41, Y2 = 45 }
        : new() { Map = this.Map.Definition, X1 = 194, X2 = 198, Y1 = 124, Y2 = 127 };

    private Player[] Mix(IReadOnlyCollection<Player> players)
    {
        Player[] result = [.. players];
        for (var i = result.Length - 1; i > 0; i--)
        {
            var other = this._random.NextInt(0, i + 1);
            (result[i], result[other]) = (result[other], result[i]);
        }

        return result;
    }

    /// <summary>Each team is a party. Somebody alone has none.</summary>
    private void MakeParties(Player[] players)
    {
        foreach (var team in players.Select((x, i) => (Player: x, Team: i % 2)).GroupBy(x => x.Team, x => x.Player))
        {
            Player[] members = [.. team];
            foreach (var member in members)
            {
                member.Party?.Remove(member);
            }

            if (members.Length > 1 && this.GameContext.PartyManager.CreateParty(members[0], members[1]) is { } party)
            {
                foreach (var member in members[2..])
                {
                    party.Add(member);
                }
            }
        }
    }

    private async ValueTask BeginBattleAsync()
    {
        this._hasBattleBegun = true;
        this.OpenDoors();
        this.ShowEventState(IllusionTempleEventStatus.BattleStarted);
        this.ShowGoldenMessage(() => PlayerMessage.IllusionTempleBattleStartedMessage);
        await this.SpawnStatueAsync().ConfigureAwait(false);
        this.StartTicking(() =>
        {
            this.ShowStates();
            if (this.PlayerCount < this.MinimumPlayerCount)
            {
                this.FinishEvent();
            }

            return default;
        });
    }

    /// <summary>Lets both teams out of the places where they have waited.</summary>
    private void OpenDoors()
    {
        const byte door = (byte)TerrainAttributeType.Water;
        var terrain = this.Map.Terrain;
        for (var x = 0; x < GameMapTerrain.SideLength; x++)
        {
            for (var y = 0; y < GameMapTerrain.SideLength; y++)
            {
                if ((terrain.AttributeMap[x, y] & door) != 0)
                {
                    terrain.ApplyTerrainAttribute((byte)x, (byte)y, door, false);
                }
            }
        }
    }

    private async ValueTask SpawnStatueAsync()
    {
        var kind = this.GameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == StatueNumber) ?? throw new InvalidOperationException("The statue with the relic isn't configured.");
        var place = StatuePlaces[this._random.NextInt(0, StatuePlaces.Length)];
        var area = new MonsterSpawnArea { MonsterDefinition = kind, GameMap = this.Map.Definition, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y, Quantity = 1, SpawnTrigger = SpawnTrigger.ManuallyForEvent };
        Interlocked.Exchange(ref this._hasStatueRelic, 1);
        await this.GameContext.MapInitializer.InitializeSpawnAsync(this.Map, area, this).ConfigureAwait(false);
        this.ShowGoldenMessage(() => PlayerMessage.IllusionTempleStatueSpawnedMessage);
    }

    private void ShowEventState(IllusionTempleEventStatus state)
        => this.ShowToAll<IIllusionTempleEventStateViewPlugIn>(x => x.ChangeEventStateAsync(this.TempleNumber, state));

    private void ShowStates()
    {
        var (time, allied, illusion) = (this.RemainingTime, (byte)this.GetPoints(IllusionTempleTeam.AlliedForces), (byte)this.GetPoints(IllusionTempleTeam.IllusionForces));
        (ushort, byte, byte)? carrier = this.FindCarrier() is { } known ? (known.Id, known.Position.X, known.Position.Y) : null;
        var members = this.Players.Select(x => (Player: x, Team: this.GetTeam(x))).Where(x => x.Team is not null).ToList();
        foreach (var (player, team) in members)
        {
            var mates = members.Where(x => x.Team == team && x.Player != player)
                .Select(x => (x.Player.Id, (byte)this.Map.Definition.Number, x.Player.Position.X, x.Player.Position.Y))
                .ToList();
            player.Show<IIllusionTempleStateViewPlugin>(x => x.UpdateStateAsync(time, allied, illusion, team!.Value, mates, carrier));
        }
    }

    private Player? FindCarrier() => this.Players.FirstOrDefault(x => this.FindQuestItem(x) is not null);

    private async ValueTask LoseRelicAsync(Player player, Point position)
    {
        var isLost = this.IsEventRunning && this.FindQuestItem(player) is not null;
        await this.TakeQuestItemsAsync(player, position).ConfigureAwait(false);
        if (isLost)
        {
            this.ShowGoldenMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.IllusionTempleRelicDroppedFormat, player.Name));
        }
    }

    private void AddSkillPoints(Player player, int points)
    {
        int result;
        lock (this._lock)
        {
            if (!this._skillPoints.TryGetValue(player, out var old))
            {
                return;
            }

            this._skillPoints[player] = result = Math.Min(MaximumSkillPoints, old + points);
        }

        ShowSkillPoints(player, result);
    }

    private bool TryPay(Player player, int points)
    {
        int result;
        lock (this._lock)
        {
            if (!this._skillPoints.TryGetValue(player, out var old) || old < points)
            {
                return false;
            }

            this._skillPoints[player] = result = old - points;
        }

        ShowSkillPoints(player, result);
        return true;
    }

    /// <summary>Finds the player on whom a skill works, if it's possible at all.</summary>
    private Player? FindTarget(Player player, short skillNumber, ushort targetId)
    {
        if (!this.IsEventRunning || !player.IsAlive || player.CurrentMap != this.Map || this.GetTeam(player) is null)
        {
            return null;
        }

        return skillNumber switch
        {
            Protection => player,
            Restraint or Weaken => this.Map.GetObject(targetId) is Player { IsAlive: true } target && this.AreOpponents(player, target) && player.Position.EuclideanDistanceTo(target.Position) <= SkillRange ? target : null,
            Tracking => player.Attributes is { } attributes && attributes[Stats.IsStunned] <= 0 && attributes[Stats.IsFrozen] <= 0 && this.FindCarrier() is { } carrier && carrier != player ? carrier : null,
            _ => null,
        };
    }

    /// <summary>Lets an effect work for a while. Everybody is told when it ends.</summary>
    private async ValueTask AddEffectAsync(Player target, short skillNumber, EffectPowerUp powerUp)
    {
        var effect = new MagicEffect(new() { Number = skillNumber, StopByDeath = true }, SkillDuration, [powerUp]);
        lock (this._lock)
        {
            this._effects[(target, skillNumber)] = effect;
        }

        await target.MagicEffectList!.AddEffectAsync(effect).ConfigureAwait(false);
        this.RunLater(SkillDuration, () =>
        {
            lock (this._lock)
            {
                // The same skill can have been used again.
                if (this._effects.GetValueOrDefault((target, skillNumber)) != effect)
                {
                    return default;
                }

                this._effects.Remove((target, skillNumber));
            }

            this.ShowToAll<IIllusionTempleSkillEndedViewPlugin>(x => x.ShowSkillEndedAsync((ushort)skillNumber, target.Id));
            return default;
        });
    }
}
