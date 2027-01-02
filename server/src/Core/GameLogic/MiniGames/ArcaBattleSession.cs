// <copyright file="ArcaBattleSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;

/// <summary>
/// Connects <see cref="ArcaBattleEngine"/> to the live game: NPC registration, battle map entry,
/// player score broadcasts, and durable per-(battle, player) winner reward payout.
/// </summary>
public sealed class ArcaBattleSession
{
    /// <summary>Default state file name used with <see cref="IHnmoStateStore"/>.</summary>
    public const string DefaultStateFile = "arca-battle-rewards.json";

    /// <summary>Event channel name published when the battle phase changes.</summary>
    public const string PhaseChangedChannel = "arca.phase";

    /// <summary>Event channel name published when battle scores are broadcast.</summary>
    public const string ScoreUpdatedChannel = "arca.scores";

    private const string StateSectionKey = "rewards";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _playerGuilds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Player> _enteredPlayers = new(StringComparer.OrdinalIgnoreCase);
    private readonly IHnmoStateStore _stateStore;
    private readonly string _stateFile;
    private readonly IClock _clock;
    private string _battleId = Guid.NewGuid().ToString("N");

    /// <summary>Initializes a new instance of the <see cref="ArcaBattleSession"/> class with an in-memory reward store.</summary>
    public ArcaBattleSession()
        : this(new InMemoryRewardStore(), DefaultStateFile, SystemClock.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ArcaBattleSession"/> class with a durable reward store.</summary>
    /// <param name="stateStore">State store used to persist per-(battle, player) reward records.</param>
    /// <param name="stateFile">State file name.</param>
    /// <param name="clock">Clock for timestamps.</param>
    public ArcaBattleSession(IHnmoStateStore stateStore, string? stateFile = null, IClock? clock = null)
    {
        this._stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        this._stateFile = string.IsNullOrWhiteSpace(stateFile) ? DefaultStateFile : stateFile;
        this._clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Gets the underlying battle engine.</summary>
    public ArcaBattleEngine Engine { get; } = new();

    /// <summary>Gets the event channel hub for battle phase and score notifications.</summary>
    public EventChannels Channels { get; } = new();

    /// <summary>Gets the current battle identifier.</summary>
    public string BattleId
    {
        get
        {
            lock (this._gate)
            {
                return this._battleId;
            }
        }
    }

    /// <summary>Gets the current phase.</summary>
    public ArcaBattlePhase Phase => this.Engine.Phase;

    /// <summary>Gets a value indicating whether all recorded rewards for the current battle have been granted.</summary>
    public bool RewardsGranted
    {
        get
        {
            var battleId = this.BattleId;
            var state = this._stateStore.Read<ArcaBattleRewardState>(this._stateFile, StateSectionKey);
            if (state is null)
            {
                return false;
            }

            var matching = state.Records.Values.Where(x => string.Equals(x.BattleId, battleId, StringComparison.OrdinalIgnoreCase)).ToList();
            return matching.Count > 0 && matching.All(x => x.Status == ArcaBattleRewardStatus.Granted);
        }
    }

    /// <summary>Builds the fixed, lowercase-normalized idempotent delivery key stored together with a reward grant.</summary>
    /// <param name="battleId">The battle identifier.</param>
    /// <param name="characterName">The character name.</param>
    /// <returns>The normalized delivery key.</returns>
    public static string MakeDeliveryKey(string battleId, string characterName)
        => $"arca-reward:{(battleId ?? string.Empty).Trim().ToLowerInvariant()}:{(characterName ?? string.Empty).Trim().ToLowerInvariant()}";

    /// <summary>Opens registration and clears prior participants for a new battle.</summary>
    /// <param name="duration">Battle duration.</param>
    /// <param name="battleId">Optional explicit battle ID (auto-generated when omitted).</param>
    public void OpenRegistration(TimeSpan? duration = null, string? battleId = null)
    {
        lock (this._gate)
        {
            this._playerGuilds.Clear();
            this._enteredPlayers.Clear();
            this._battleId = string.IsNullOrWhiteSpace(battleId) ? Guid.NewGuid().ToString("N") : battleId;
            this.Engine.OpenRegistration(duration);
        }

        this.Channels.Publish(PhaseChangedChannel, "registration");
    }

    /// <summary>Registers a player at the Arca Battle NPC.</summary>
    /// <param name="player">The player.</param>
    /// <param name="guildName">The player's guild name.</param>
    /// <returns><c>true</c> if registered; otherwise <c>false</c>.</returns>
    public bool TryRegisterPlayer(Player player, string guildName)
    {
        var charName = player.SelectedCharacter?.Name;
        if (string.IsNullOrWhiteSpace(charName) || string.IsNullOrWhiteSpace(guildName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (!this.Engine.TryRegister(guildName, charName))
            {
                return false;
            }

            this._playerGuilds[charName] = guildName;
            return true;
        }
    }

    /// <summary>Registers a character by name (including offline members).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="guildName">The guild name.</param>
    /// <returns><c>true</c> if registered.</returns>
    public bool TryRegisterCharacter(string characterName, string guildName)
    {
        if (string.IsNullOrWhiteSpace(characterName) || string.IsNullOrWhiteSpace(guildName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (!this.Engine.TryRegister(guildName, characterName))
            {
                return false;
            }

            this._playerGuilds[characterName] = guildName;
            return true;
        }
    }

    /// <summary>Starts the battle.</summary>
    /// <param name="nowUtc">Start time in UTC.</param>
    /// <returns><c>true</c> if started.</returns>
    public bool TryStartBattle(DateTime nowUtc)
    {
        var started = this.Engine.TryStartBattle(nowUtc);
        if (started)
        {
            this.Channels.Publish(PhaseChangedChannel, "battle");
        }

        return started;
    }

    /// <summary>Enters a registered player onto the battle map once the battle has started.</summary>
    /// <param name="player">The player.</param>
    /// <param name="battleMap">The destination battle map.</param>
    /// <param name="spawnPoint">The spawn tile on <paramref name="battleMap"/>.</param>
    /// <returns><c>true</c> if the player entered the map.</returns>
    public async ValueTask<bool> TryEnterBattleMapAsync(Player player, GameMap battleMap, Point spawnPoint)
    {
        var charName = player.SelectedCharacter?.Name;
        if (string.IsNullOrWhiteSpace(charName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (this.Engine.Phase != ArcaBattlePhase.Battle || !this._playerGuilds.ContainsKey(charName))
            {
                return false;
            }

            this._enteredPlayers[charName] = player;
        }

        if (player.CurrentMap != battleMap)
        {
            await player.WarpToAsync(new ExitGate
            {
                Map = battleMap.Definition,
                X1 = spawnPoint.X,
                X2 = spawnPoint.X,
                Y1 = spawnPoint.Y,
                Y2 = spawnPoint.Y,
            }).ConfigureAwait(false);
        }
        else
        {
            await battleMap.MoveAsync(player, spawnPoint, Views.World.MoveType.Instant).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Formats current guild scores for display to players.</summary>
    /// <returns>Human-readable score summary string.</returns>
    public string FormatScoresMessage()
    {
        lock (this._gate)
        {
            var guilds = this._playerGuilds.Values
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(g => (Guild: g, Score: this.Engine.Scoreboard.GetScore(g)))
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Guild, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (guilds.Count == 0)
            {
                return "Arca Battle: no guilds registered.";
            }

            return "Arca Battle Scores: " + string.Join(" | ", guilds.Select(x => $"{x.Guild}: {x.Score}"));
        }
    }

    /// <summary>Sends the formatted score summary to all players who entered the battle.</summary>
    /// <returns>Number of players notified.</returns>
    public int BroadcastScores()
    {
        Player[] recipients;
        var message = this.FormatScoresMessage();
        lock (this._gate)
        {
            recipients = [.. this._enteredPlayers.Values];
        }

        for (var i = 0; i < recipients.Length; i++)
        {
            var p = recipients[i];
            p.Show<IShowMessagePlugIn>(v => v.ShowMessageAsync(message, Interfaces.MessageType.GoldenCenter));
        }

        this.Channels.Publish(ScoreUpdatedChannel, message);
        return recipients.Length;
    }

    /// <summary>
    /// Ends the active battle (if still running), persists <see cref="ArcaBattleRewardStatus.Pending"/> records for every registered winner,
    /// and delivers each winner through <paramref name="deliverWinnerAsync"/> (typically wired to <c>RealmHost.DeliverArcaBattleRewardAsync</c>).
    /// Outcomes: <c>true</c> → <see cref="ArcaBattleRewardStatus.Granted"/>, <c>false</c> (e.g. full bag) → <see cref="ArcaBattleRewardStatus.Pending"/>,
    /// exception (e.g. lost connection before commit) → <see cref="ArcaBattleRewardStatus.Unknown"/>.
    /// </summary>
    /// <param name="deliverWinnerAsync">Transactional delivery delegate taking (battleId, characterName, winnerScore, cancellationToken).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of winners newly granted during this call.</returns>
    public async ValueTask<int> CompleteBattleAndPayWinnersAsync(
        Func<string, string, int, CancellationToken, Task<bool>> deliverWinnerAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deliverWinnerAsync);

        var ended = false;
        lock (this._gate)
        {
            if (this.Engine.Phase == ArcaBattlePhase.Battle)
            {
                this.Engine.TryEndBattle();
                ended = true;
            }
        }

        if (ended)
        {
            this.Channels.Publish(PhaseChangedChannel, "ended");
        }

        this.RecordWinnersPending();

        string battleId;
        List<(string Name, int Score)> pendingWinners = [];
        lock (this._gate)
        {
            if (this.Engine.Phase != ArcaBattlePhase.Ended
                || this.Engine.LastResult is not { WinnerGuild: not null })
            {
                return 0;
            }

            battleId = this._battleId;
        }

        this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
        {
            var next = current ?? new ArcaBattleRewardState();
            foreach (var rec in next.Records.Values)
            {
                if (string.Equals(rec.BattleId, battleId, StringComparison.OrdinalIgnoreCase)
                    && rec.Status == ArcaBattleRewardStatus.Pending)
                {
                    rec.Status = ArcaBattleRewardStatus.InProgress;
                    pendingWinners.Add((rec.CharacterName, rec.WinnerScore));
                }
            }

            return next;
        });

        var grantedCount = 0;
        for (var i = 0; i < pendingWinners.Count; i++)
        {
            var (charName, score) = pendingWinners[i];
            var key = MakeKey(battleId, charName);
            bool? delivered;
            try
            {
                delivered = await deliverWinnerAsync(battleId, charName, score, cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Lost connection or uncertain error must stay Unknown (never blind retry).
            catch
#pragma warning restore CA1031
            {
                delivered = null;
            }

            var now = this._clock.UtcNow;
            this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
            {
                var next = current ?? new ArcaBattleRewardState();
                if (next.Records.TryGetValue(key, out var rec))
                {
                    switch (delivered)
                    {
                        case true:
                            rec.Status = ArcaBattleRewardStatus.Granted;
                            rec.GrantedAtUtc = now;
                            break;
                        case false:
                            rec.Status = ArcaBattleRewardStatus.Pending;
                            break;
                        default:
                            rec.Status = ArcaBattleRewardStatus.Unknown;
                            break;
                    }
                }

                return next;
            });

            if (delivered == true)
            {
                grantedCount++;
            }
        }

        return grantedCount;
    }

    /// <summary>
    /// Persists a <see cref="ArcaBattleRewardStatus.Pending"/> record for every registered member of the winning guild
    /// (online or offline), then attempts delivery for online entered winners. Failed or bag-full deliveries stay
    /// <see cref="ArcaBattleRewardStatus.Pending"/> for retry or next login; granted rewards are never paid twice.
    /// </summary>
    /// <param name="grantReward">Callback returning <c>true</c> if the reward was handed over, or <c>false</c> (e.g. bag full) to keep it pending.</param>
    /// <returns>Number of winners newly granted on this call.</returns>
    public async ValueTask<int> TryGrantWinnerRewardsOnceAsync(Func<Player, int, ValueTask<bool>> grantReward)
    {
        ArgumentNullException.ThrowIfNull(grantReward);

        this.RecordWinnersPending();

        List<(string Name, Player Player)> onlineWinners;
        string battleId;
        lock (this._gate)
        {
            if (this.Engine.Phase != ArcaBattlePhase.Ended
                || this.Engine.LastResult is not { WinnerGuild: { } winnerGuild })
            {
                return 0;
            }

            battleId = this._battleId;
            onlineWinners = [];
            foreach (var (charName, player) in this._enteredPlayers)
            {
                if (this._playerGuilds.TryGetValue(charName, out var guild)
                    && string.Equals(guild, winnerGuild, StringComparison.OrdinalIgnoreCase))
                {
                    onlineWinners.Add((charName, player));
                }
            }
        }

        var grantedCount = 0;
        for (var i = 0; i < onlineWinners.Count; i++)
        {
            var (name, player) = onlineWinners[i];
            if (await this.TryDeliverOneAsync(battleId, name, player, grantReward).ConfigureAwait(false))
            {
                grantedCount++;
            }
        }

        return grantedCount;
    }

    /// <summary>Delivers all owed (<see cref="ArcaBattleRewardStatus.Pending"/>) rewards for <paramref name="player"/> across restarts and logins.</summary>
    /// <param name="player">The player claiming owed rewards.</param>
    /// <param name="grantReward">Callback returning <c>true</c> if delivered, or <c>false</c> if it must remain pending (e.g. bag full).</param>
    /// <returns>Number of pending rewards delivered on this call.</returns>
    public async ValueTask<int> ClaimPendingRewardsOnLoginAsync(Player player, Func<Player, int, ValueTask<bool>> grantReward)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grantReward);

        var charName = player.SelectedCharacter?.Name;
        if (string.IsNullOrWhiteSpace(charName))
        {
            return 0;
        }

        var state = this._stateStore.Read<ArcaBattleRewardState>(this._stateFile, StateSectionKey);
        if (state is null)
        {
            return 0;
        }

        var pendingBattleIds = state.Records.Values
            .Where(x => string.Equals(x.CharacterName, charName, StringComparison.OrdinalIgnoreCase)
                && x.Status == ArcaBattleRewardStatus.Pending)
            .Select(x => x.BattleId)
            .ToList();

        var grantedCount = 0;
        for (var i = 0; i < pendingBattleIds.Count; i++)
        {
            if (await this.TryDeliverOneAsync(pendingBattleIds[i], charName, player, grantReward).ConfigureAwait(false))
            {
                grantedCount++;
            }
        }

        return grantedCount;
    }

    /// <summary>Gets the persisted reward record for a battle and character, if any.</summary>
    /// <param name="battleId">The battle identifier.</param>
    /// <param name="characterName">The character name.</param>
    /// <returns>The record, or <c>null</c>.</returns>
    public ArcaBattleRewardRecord? GetRewardRecord(string battleId, string characterName)
    {
        var state = this._stateStore.Read<ArcaBattleRewardState>(this._stateFile, StateSectionKey);
        return state is not null && state.Records.TryGetValue(MakeKey(battleId, characterName), out var rec) ? rec : null;
    }

    /// <summary>
    /// Atomically delivers a reward AND persists <see cref="ArcaBattleRewardStatus.Granted"/> + <see cref="ArcaBattleRewardRecord.GrantedAtUtc"/>
    /// in a single <see cref="IHnmoStateStore.Update{T}"/> step so a crash cannot leave a handed-over reward unmarked.
    /// </summary>
    /// <param name="battleId">The battle identifier.</param>
    /// <param name="characterName">The character name.</param>
    /// <param name="grantAction">Synchronous reward handoff executed inside the same atomic store update; return <c>true</c> only if handed over.</param>
    /// <returns><c>true</c> if the reward was granted and marked atomically.</returns>
    public bool TryGrantAndMarkAtomically(string battleId, string characterName, Func<int, bool> grantAction)
    {
        ArgumentNullException.ThrowIfNull(grantAction);
        if (string.IsNullOrWhiteSpace(battleId) || string.IsNullOrWhiteSpace(characterName))
        {
            return false;
        }

        var key = MakeKey(battleId, characterName);
        var now = this._clock.UtcNow;
        var granted = false;

        this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
        {
            var next = current ?? new ArcaBattleRewardState();
            if (!next.Records.TryGetValue(key, out var rec) || rec.Status == ArcaBattleRewardStatus.Granted)
            {
                return next;
            }

            if (grantAction(rec.WinnerScore))
            {
                rec.Status = ArcaBattleRewardStatus.Granted;
                rec.GrantedAtUtc = now;
                granted = true;
            }
            else
            {
                rec.Status = ArcaBattleRewardStatus.Pending;
            }

            return next;
        });

        return granted;
    }

    /// <summary>
    /// Recovers records left in <see cref="ArcaBattleRewardStatus.InProgress"/> after a process restart.
    /// Rule: a record with <see cref="ArcaBattleRewardRecord.GrantedAtUtc"/> set is normalized to <see cref="ArcaBattleRewardStatus.Granted"/>
    /// (never paid twice); one without <see cref="ArcaBattleRewardRecord.GrantedAtUtc"/> is moved to <see cref="ArcaBattleRewardStatus.Unknown"/>
    /// so it is never retried blindly and can be settled later via <see cref="ReconcileUnknownRewards"/> or <see cref="ResolveUnknownReward"/>.
    /// </summary>
    /// <returns>Number of <see cref="ArcaBattleRewardStatus.InProgress"/> records recovered.</returns>
    public int RecoverInProgressOnStartup()
    {
        var recovered = 0;
        this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
        {
            var next = current ?? new ArcaBattleRewardState();
            foreach (var rec in next.Records.Values)
            {
                if (rec.Status == ArcaBattleRewardStatus.InProgress)
                {
                    rec.Status = rec.GrantedAtUtc is not null
                        ? ArcaBattleRewardStatus.Granted
                        : ArcaBattleRewardStatus.Unknown;
                    recovered++;
                }
            }

            return next;
        });

        return recovered;
    }

    /// <summary>Settles an <see cref="ArcaBattleRewardStatus.Unknown"/> reward after reconciliation.</summary>
    /// <param name="battleId">The battle identifier.</param>
    /// <param name="characterName">The character name.</param>
    /// <param name="wasGiven"><c>true</c> if confirmed delivered (marks <see cref="ArcaBattleRewardStatus.Granted"/>); <c>false</c> to return to <see cref="ArcaBattleRewardStatus.Pending"/>.</param>
    /// <returns><c>true</c> if the record was in <see cref="ArcaBattleRewardStatus.Unknown"/> and settled.</returns>
    public bool ResolveUnknownReward(string battleId, string characterName, bool wasGiven)
    {
        var key = MakeKey(battleId, characterName);
        var now = this._clock.UtcNow;
        var resolved = false;
        this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
        {
            var next = current ?? new ArcaBattleRewardState();
            if (next.Records.TryGetValue(key, out var rec) && rec.Status == ArcaBattleRewardStatus.Unknown)
            {
                if (wasGiven)
                {
                    rec.Status = ArcaBattleRewardStatus.Granted;
                    rec.GrantedAtUtc = now;
                }
                else
                {
                    rec.Status = ArcaBattleRewardStatus.Pending;
                }

                resolved = true;
            }

            return next;
        });

        return resolved;
    }

    /// <summary>
    /// Automatically settles <see cref="ArcaBattleRewardStatus.Unknown"/> records by checking whether the fixed
    /// <see cref="ArcaBattleRewardRecord.DeliveryKey"/> was persisted alongside the reward:
    /// <c>true</c> → <see cref="ArcaBattleRewardStatus.Granted"/>,
    /// <c>false</c> → <see cref="ArcaBattleRewardStatus.Pending"/>,
    /// <c>null</c> or exception → stays <see cref="ArcaBattleRewardStatus.Unknown"/>.
    /// </summary>
    /// <param name="hasDeliveryKey">Lookup returning <c>true</c> if the key exists in reward storage, <c>false</c> if absent, or <c>null</c> if unavailable.</param>
    /// <returns>Number of <see cref="ArcaBattleRewardStatus.Unknown"/> records settled.</returns>
    public int ReconcileUnknownRewards(Func<string, bool?> hasDeliveryKey)
    {
        ArgumentNullException.ThrowIfNull(hasDeliveryKey);
        var settled = 0;
        var now = this._clock.UtcNow;

        this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
        {
            var next = current ?? new ArcaBattleRewardState();
            foreach (var rec in next.Records.Values)
            {
                if (rec.Status != ArcaBattleRewardStatus.Unknown)
                {
                    continue;
                }

                var deliveryKey = string.IsNullOrWhiteSpace(rec.DeliveryKey)
                    ? MakeDeliveryKey(rec.BattleId, rec.CharacterName)
                    : rec.DeliveryKey;
                bool? found;
                try
                {
                    found = hasDeliveryKey(deliveryKey);
                }
#pragma warning disable CA1031 // Lookup failure leaves the record Unknown for safety.
                catch
#pragma warning restore CA1031
                {
                    found = null;
                }

                if (found == true)
                {
                    rec.Status = ArcaBattleRewardStatus.Granted;
                    rec.GrantedAtUtc ??= now;
                    settled++;
                }
                else if (found == false)
                {
                    rec.Status = ArcaBattleRewardStatus.Pending;
                    settled++;
                }
            }

            return next;
        });

        return settled;
    }

    /// <summary>Runs <see cref="RecoverInProgressOnStartup"/> and optionally <see cref="ReconcileUnknownRewards"/> on host startup.</summary>
    /// <param name="hasDeliveryKey">Optional delivery-key lookup for automatic reconciliation of unknown records.</param>
    /// <returns>Tuple of recovered <c>InProgress</c> count and settled <c>Unknown</c> count.</returns>
    public (int Recovered, int Reconciled) RecoverAndReconcileOnStartup(Func<string, bool?>? hasDeliveryKey = null)
    {
        var recovered = this.RecoverInProgressOnStartup();
        var reconciled = hasDeliveryKey is null ? 0 : this.ReconcileUnknownRewards(hasDeliveryKey);
        return (recovered, reconciled);
    }

    /// <summary>Resets the in-memory session back to idle without erasing durable reward history.</summary>
    public void Reset()
    {
        lock (this._gate)
        {
            this._playerGuilds.Clear();
            this._enteredPlayers.Clear();
            this.Engine.Reset();
        }
    }

    private static string MakeKey(string battleId, string characterName) => $"{battleId}|{characterName}";

    private void RecordWinnersPending()
    {
        List<(string BattleId, string CharName, string Guild, int Score)> toRecord = [];
        var now = this._clock.UtcNow;
        lock (this._gate)
        {
            if (this.Engine.Phase != ArcaBattlePhase.Ended
                || this.Engine.LastResult is not { WinnerGuild: { } winnerGuild, WinnerScore: var score })
            {
                return;
            }

            foreach (var (charName, guild) in this._playerGuilds)
            {
                if (string.Equals(guild, winnerGuild, StringComparison.OrdinalIgnoreCase))
                {
                    toRecord.Add((this._battleId, charName, guild, score));
                }
            }
        }

        if (toRecord.Count == 0)
        {
            return;
        }

        this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
        {
            var next = current ?? new ArcaBattleRewardState();
            for (var i = 0; i < toRecord.Count; i++)
            {
                var item = toRecord[i];
                var key = MakeKey(item.BattleId, item.CharName);
                if (!next.Records.ContainsKey(key))
                {
                    next.Records[key] = new ArcaBattleRewardRecord
                    {
                        BattleId = item.BattleId,
                        CharacterName = item.CharName,
                        GuildName = item.Guild,
                        DeliveryKey = MakeDeliveryKey(item.BattleId, item.CharName),
                        WinnerScore = item.Score,
                        Status = ArcaBattleRewardStatus.Pending,
                        RecordedAtUtc = now,
                    };
                }
            }

            return next;
        });
    }

    private async ValueTask<bool> TryDeliverOneAsync(string battleId, string characterName, Player player, Func<Player, int, ValueTask<bool>> grantReward)
    {
        var key = MakeKey(battleId, characterName);
        var score = 0;
        var claimed = false;

        this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
        {
            var next = current ?? new ArcaBattleRewardState();
            if (next.Records.TryGetValue(key, out var rec) && rec.Status == ArcaBattleRewardStatus.Pending)
            {
                rec.Status = ArcaBattleRewardStatus.InProgress;
                score = rec.WinnerScore;
                claimed = true;
            }

            return next;
        });

        if (!claimed)
        {
            return false;
        }

        bool? delivered;
        try
        {
            delivered = await grantReward(player, score).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Unknown outcome must NEVER reset to Pending (risk of double payout).
        catch
#pragma warning restore CA1031
        {
            delivered = null;
        }

        var now = this._clock.UtcNow;
        this._stateStore.Update<ArcaBattleRewardState>(this._stateFile, StateSectionKey, current =>
        {
            var next = current ?? new ArcaBattleRewardState();
            if (next.Records.TryGetValue(key, out var rec))
            {
                switch (delivered)
                {
                    case true:
                        rec.Status = ArcaBattleRewardStatus.Granted;
                        rec.GrantedAtUtc = now;
                        break;
                    case false:
                        rec.Status = ArcaBattleRewardStatus.Pending;
                        break;
                    default:
                        rec.Status = ArcaBattleRewardStatus.Unknown;
                        break;
                }
            }

            return next;
        });

        return delivered == true;
    }

    private sealed class InMemoryRewardStore : IHnmoStateStore
    {
        private readonly Lock _lock = new();
        private readonly Dictionary<string, object?> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            lock (this._lock)
            {
                return this._sections.TryGetValue($"{fileName}:{sectionKey}", out var value) ? value as T : null;
            }
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            lock (this._lock)
            {
                var key = $"{fileName}:{sectionKey}";
                var next = updater(this._sections.TryGetValue(key, out var value) ? value as T : null);
                this._sections[key] = next;
                return next;
            }
        }
    }
}
