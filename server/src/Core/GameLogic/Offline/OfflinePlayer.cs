// <copyright file="OfflinePlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>A player whose character goes on without a client.</summary>
/// <remarks>Missing: the personal store without a client, which belongs to the originals of HNMO.</remarks>
public class OfflinePlayer : Player
{
    private static readonly TimeSpan HitMemory = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<Monster, DateTime> _hits = new();
    private PlayerHit? _lastPlayerAttacker;
    private OfflinePlayerMuHelper? _helper;
    private PeriodicWork? _offTradeMonitor;
    private int _offTradePendingSave;
    private int _isStopping;

    /// <summary>Initializes a new instance of the <see cref="OfflinePlayer"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    public OfflinePlayer(IGameContext gameContext)
        : base(gameContext)
    {
        // Somebody else can end it as well, for example the host. The player waits for this call, so its end can't be awaited here.
        this.PlayerDisconnected += _ =>
        {
            this.RunInBackground(this.StopAsync);
            return default;
        };
    }

    /// <summary>Gets the login name of the account; <c>null</c> before <see cref="InitializeAsync"/>.</summary>
    public string? AccountLoginName { get; private set; }

    /// <summary>Gets when it began, in UTC.</summary>
    public DateTime StartTimestamp { get; private set; }

    /// <summary>Gets the place around which it hunts.</summary>
    public Point HuntingOrigin { get; protected set; }

    /// <summary>Gets a value indicating whether it goes on after a death. Otherwise that's the end.</summary>
    public virtual bool RespawnAndContinue => false;

    /// <summary>Gets a value indicating whether this offline session is an <c>/offtrade</c> personal store.</summary>
    public bool IsOffTrade { get; private set; }

    /// <summary>Gets a value indicating whether the <c>/offtrade</c> session stops automatically when sold out.</summary>
    public bool OffTradeStopWhenSoldOut { get; private set; }

    /// <summary>Gets the optional UTC expiration timestamp for an <c>/offtrade</c> session.</summary>
    public DateTime? OffTradeExpiresAtUtc { get; private set; }

    /// <summary>Gets the player whom it attacks before any monster, as long as that's allowed.</summary>
    internal virtual Player? Opponent => this.GetRecentPlayerAttacker();

    /// <summary>Gets what it attacks before all monsters, if there is something.</summary>
    internal virtual IAttackable? Objective => null;

    /// <summary>Loads the account, brings the character into the world where it was, and lets it play.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <returns><c>false</c> if that's not possible. Then <see cref="StopAsync"/> has to follow.</returns>
    /// <remarks>Unconfirmed: an account which is a template is refused, because its players only have copies.</remarks>
    public ValueTask<bool> InitializeAsync(string loginName, string characterName)
        => this.InitializeAsync(loginName, account => account.Characters.FirstOrDefault(x => x.Name == characterName));

    /// <summary>Ends it: the character is saved and leaves the world and its party. Only the first call does something.</summary>
    /// <returns>The task.</returns>
    public virtual async ValueTask StopAsync()
    {
        if (Interlocked.Exchange(ref this._isStopping, 1) != 0)
        {
            return;
        }

        if (this._helper is { } helper)
        {
            await helper.DisposeAsync().ConfigureAwait(false);
        }

        if (this._offTradeMonitor is { } monitor)
        {
            monitor.Stop();
        }

        if (this.SelectedCharacter is { } character)
        {
            this.GameContext.PartyManager.OnMemberLeft(this, character.Id, false);
        }

        await this.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Loads the account, brings a character into the world where it was, and lets it play.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="select">Selects the character; <c>null</c> if it's not possible.</param>
    /// <returns><c>false</c> if that's not possible. Then <see cref="StopAsync"/> has to follow.</returns>
    internal async ValueTask<bool> InitializeAsync(string loginName, Func<Account, Character?> select)
    {
        if (this.PlayerState.CurrentState != GameLogic.PlayerState.Initial
            || await this.RunPersistenceExclusiveAsync(() => this.PersistenceContext.GetAccountByLoginNameAsync(loginName)).ConfigureAwait(false) is not { IsTemplate: false } account
            || select(account) is not { } character)
        {
            return false;
        }

        this.Account = account;
        this.AccountLoginName = account.LoginName;
        foreach (var state in new[] { GameLogic.PlayerState.LoginScreen, GameLogic.PlayerState.Authenticated, GameLogic.PlayerState.CharacterSelection })
        {
            if (!await this.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false))
            {
                return false;
            }
        }

        if (!await this.EnterWorldAsync(character).ConfigureAwait(false))
        {
            return false;
        }

        await this.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        this.StartTimestamp = this.GameContext.Clock.UtcNow;
        this.HuntingOrigin = this.Position;
        this._helper = new(this);
        this._helper.Start();
        this.OnStarted();
        return true;
    }

    /// <summary>Marks that a personal store sale mutated this offline shop so the 5-second monitor persists progress.</summary>
    internal void NotifyOffTradeStoreMutated() => Interlocked.Exchange(ref this._offTradePendingSave, 1);

    /// <summary>Brings the character back into the world as a passive <c>/offtrade</c> store with a 5-second monitor.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="characterName">The character name.</param>
    /// <param name="storeName">The open store title.</param>
    /// <param name="itemPrices">The snapshotted slot prices to restore after entering world.</param>
    /// <param name="decision">The evaluated <c>/offtrade</c> parameters.</param>
    /// <returns><c>true</c> if the character entered the world as an active <c>/offtrade</c> seller.</returns>
    internal async ValueTask<bool> InitializeOffTradeAsync(
        string loginName,
        string characterName,
        string? storeName,
        IReadOnlyDictionary<byte, HNMO.GameLogic.PlayerShopCurrencies.ShopPrice> itemPrices,
        HNMO.GameLogic.PlugIns.OfflineTrade.OfflineTradeDecision decision)
    {
        if (this.PlayerState.CurrentState != GameLogic.PlayerState.Initial
            || await this.RunPersistenceExclusiveAsync(() => this.PersistenceContext.GetAccountByLoginNameAsync(loginName)).ConfigureAwait(false) is not { IsTemplate: false } account
            || account.Characters.FirstOrDefault(x => x.Name == characterName) is not { } character)
        {
            return false;
        }

        this.Account = account;
        this.AccountLoginName = account.LoginName;
        foreach (var state in new[] { GameLogic.PlayerState.LoginScreen, GameLogic.PlayerState.Authenticated, GameLogic.PlayerState.CharacterSelection })
        {
            if (!await this.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false))
            {
                return false;
            }
        }

        if (!await this.EnterWorldAsync(character).ConfigureAwait(false))
        {
            return false;
        }

        await this.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        this.StartTimestamp = this.GameContext.Clock.UtcNow;
        this.HuntingOrigin = this.Position;
        this.IsOffTrade = true;
        this.OffTradeStopWhenSoldOut = decision.StopWhenSoldOut;
        this.OffTradeExpiresAtUtc = decision.MaxDurationHours > 0
            ? this.StartTimestamp + TimeSpan.FromHours(decision.MaxDurationHours)
            : null;

        if (this.SelectedCharacter is { } selected && this.ShopStorage is { } shop)
        {
            foreach (var item in shop.Items)
            {
                if (itemPrices.TryGetValue(item.ItemSlot, out var price))
                {
                    HNMO.GameLogic.PlayerShopCurrencies.ShopPrice.Set(item, price);
                }
            }

            if (!string.IsNullOrWhiteSpace(storeName))
            {
                selected.StoreName = storeName;
            }

            selected.IsStoreOpened = true;
            shop.StoreOpen = true;
            await this.ForEachWorldObserverAsync<HNMO.GameLogic.Views.PlayerShop.IPlayerShopOpenedPlugIn>(
                x => x.PlayerShopOpenedAsync(this),
                true).ConfigureAwait(false);
        }

        var monitor = new PeriodicWork(
            this.GameContext.Clock,
            this.Logger,
            static () => TimeSpan.FromSeconds(5),
            this.MonitorOffTradeAsync);
        this._offTradeMonitor = monitor;
        monitor.Start();
        this.OnStarted();
        return true;
    }

    /// <inheritdoc />
    internal override void OnHitBy(ICombatant attacker)
    {
        if (attacker is Monster monster)
        {
            foreach (var old in this._hits.Keys.Where(x => !this.WasHitBy(x)))
            {
                this._hits.TryRemove(old, out _);
            }

            this._hits[monster] = this.GameContext.Clock.UtcNow;
        }
        else if (attacker is Player player && player != this)
        {
            Volatile.Write(ref this._lastPlayerAttacker, new PlayerHit(player, this.GameContext.Clock.UtcNow));
        }
    }

    /// <inheritdoc />
    internal override void OnHitBy(ICombatant attacker, HitInfo hit)
    {
        if (attacker is Monster)
        {
            this.OnHitBy(attacker);
            return;
        }

        if (attacker is Player && hit.TotalDamage > 0 && (hit.Attributes & DamageAttributes.Reflected) == 0)
        {
            this.OnHitBy(attacker);
        }
    }

    /// <summary>Determines whether a monster has hit it in the last seconds.</summary>
    /// <param name="monster">The monster.</param>
    /// <returns><c>true</c>, if it has.</returns>
    internal bool WasHitBy(Monster monster) => this._hits.TryGetValue(monster, out var time) && this.GameContext.Clock.UtcNow - time <= HitMemory;

    /// <summary>Does what others have left to do for the next step of the character.</summary>
    /// <returns>The task.</returns>
    internal virtual ValueTask DoPendingActionsAsync() => default;

    /// <summary>Is called after too many failures in a row. Nothing plays the character any more.</summary>
    internal virtual void OnHelperFailed() => this.RunInBackground(this.StopAsync);

    /// <summary>Is called when the character has begun to play.</summary>
    protected virtual void OnStarted()
    {
    }

    /// <inheritdoc />
    protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => NoViews.Instance;

    private Player? GetRecentPlayerAttacker()
    {
        var hit = Volatile.Read(ref this._lastPlayerAttacker);
        if (hit is null || this.GameContext.Clock.UtcNow - hit.Time > HitMemory)
        {
            return null;
        }

        var maxDistance = 2 * CombatHandler.CalculateHuntingRange(this.MuHelperSettings);
        return hit.Attacker is { IsAlive: true, CurrentMap: { } map } attacker
            && map == this.CurrentMap
            && MovementHandler.GetDistance(this.Position, attacker.Position) <= maxDistance
            && Bots.BotPvpRules.IsLegalPvpTarget(this, attacker)
            ? attacker
            : null;
    }

    private async ValueTask MonitorOffTradeAsync()
    {
        if (Interlocked.Exchange(ref this._offTradePendingSave, 0) != 0)
        {
            await this.SaveProgressAsync().ConfigureAwait(false);
        }

        var nowUtc = this.GameContext.Clock.UtcNow;
        var expired = this.OffTradeExpiresAtUtc is { } expiresUtc && nowUtc >= expiresUtc;
        var shop = this.ShopStorage;
        var storeClosed = shop?.StoreOpen != true;
        var soldOut = this.OffTradeStopWhenSoldOut && (shop?.Items.Count ?? 0) == 0;
        if (expired || storeClosed || soldOut)
        {
            this._offTradeMonitor?.Stop();
            this.RunInBackground(this.StopAsync);
        }
    }

    private sealed record PlayerHit(Player Attacker, DateTime Time);
}
