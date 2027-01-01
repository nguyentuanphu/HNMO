// <copyright file="JewelBankPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.JewelBank;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using Microsoft.Extensions.Logging;

/// <summary>Provides per-account Jewel Bank storage (including bound jewels, pending withdrawals, freeze-on-unknown-commit recovery) and state JSON.</summary>
[Guid("B918E2F4-40A9-4D17-9F1C-8A0E5B4C2391")]
[PlugIn]
[Display(Name = nameof(PlugInResources.JewelBankPlugIn_Name), Description = nameof(PlugInResources.JewelBankPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class JewelBankPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<JewelBankConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "jewelBank";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _accountLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, FrozenBankOperation> _frozenInMemory = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, FrozenBankOperation> _pendingFreezeWrites = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _referenceCacheLock = new();
    private readonly Queue<string> _recentReferenceOrder = new();
    private readonly HashSet<string> _recentReferenceSet = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public JewelBankConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Gets or sets an optional logger used for freeze-persistence errors and retries.</summary>
    public ILogger? Logger { get; set; }

    /// <summary>Gets the number of account freezes still waiting to be persisted to <see cref="StateStore"/>.</summary>
    public int PendingFreezeWriteCount => this._pendingFreezeWrites.Count;

    /// <summary>Gets or sets an optional hook used to persist player state before writing the bank file.</summary>
    public Func<Player, bool>? SavePlayer { get; set; }

    /// <summary>Gets or sets an optional tri-state async hook (<c>true</c> saved, <c>false</c> definitively refused, <c>null</c> unknown outcome).</summary>
    public Func<Player, ValueTask<bool?>>? SavePlayerOutcome { get; set; }

    /// <summary>Gets the number of completed operation references currently held in the bounded in-memory cache.</summary>
    public int CachedCompletedReferenceCount
    {
        get
        {
            lock (this._referenceCacheLock)
            {
                return this._recentReferenceSet.Count;
            }
        }
    }

    /// <summary>Finds the active <see cref="JewelBankPlugIn"/> on <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The registered plug-in, or <c>null</c> if absent.</returns>
    public static JewelBankPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<JewelBankPlugIn>();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new JewelBankConfiguration();

    /// <summary>Gets a value indicating whether <paramref name="login"/> is currently frozen pending reconciliation of an unknown commit outcome.</summary>
    /// <param name="login">The account login name.</param>
    /// <returns><c>true</c> if frozen; otherwise <c>false</c>.</returns>
    public bool IsAccountFrozen(string login)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return false;
        }

        if (this._frozenInMemory.ContainsKey(login))
        {
            return true;
        }

        var state = this.TryReadState();
        return state?.FrozenAccounts.ContainsKey(login) is true;
    }

    /// <summary>Retries persisting any account freezes whose earlier <see cref="StateStore"/> write failed.</summary>
    /// <param name="logger">Optional logger overriding <see cref="Logger"/>.</param>
    /// <returns>The number of queued freeze records persisted on this pass.</returns>
    public int RetryPendingFreezes(ILogger? logger = null)
    {
        if (this._pendingFreezeWrites.IsEmpty)
        {
            return 0;
        }

        var log = logger ?? this.Logger;
        var cfg = this.Configuration ?? new JewelBankConfiguration();
        var persisted = 0;

        foreach (var (login, record) in this._pendingFreezeWrites.ToArray())
        {
            if (!this._frozenInMemory.TryGetValue(login, out var active) || !ReferenceEquals(active, record))
            {
                this._pendingFreezeWrites.TryRemove(new KeyValuePair<string, FrozenBankOperation>(login, record));
                continue;
            }

            try
            {
                this.StateStore.Update<JewelBankState>(
                    cfg.FileName,
                    SectionKey,
                    existing =>
                    {
                        var state = existing ?? new JewelBankState();
                        state.FrozenAccounts[login] = record;
                        return state;
                    });
                this._pendingFreezeWrites.TryRemove(new KeyValuePair<string, FrozenBankOperation>(login, record));
                persisted++;
            }
#pragma warning disable CA1031 // Keep account frozen in memory and queued for retry until StateStore succeeds.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                log?.LogError(ex, "Could not persist Jewel Bank freeze for account {Login}; keeping queued for retry.", login);
            }
        }

        return persisted;
    }

    /// <summary>Clears an account freeze strictly after reconciling balances from durable proof on next login or recovery.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="confirmedBalances">Optional confirmed durable balances to replace the account's bank map.</param>
    public void ReconcileFrozenAccount(string login, IReadOnlyDictionary<string, int>? confirmedBalances = null)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        this._frozenInMemory.TryRemove(login, out _);
        this._pendingFreezeWrites.TryRemove(login, out _);
        var cfg = this.Configuration ?? new JewelBankConfiguration();
        this.StateStore.Update<JewelBankState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new JewelBankState();
                state.FrozenAccounts.Remove(login);
                if (confirmedBalances is not null)
                {
                    var next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (key, value) in confirmedBalances)
                    {
                        next[key] = Math.Max(0, value);
                    }

                    state.BalancesByAccount[login] = next;
                }

                return state;
            });
    }

    /// <summary>Queues a pending (for example website) jewel withdrawal idempotently for later claim/login delivery.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="key">The jewel key.</param>
    /// <param name="quantity">The quantity to deliver.</param>
    /// <param name="bound">Whether the jewels are bound.</param>
    /// <param name="reference">Optional unique reference for replay protection.</param>
    /// <returns>The created or existing pending withdrawal identifier.</returns>
    public string QueueWithdrawal(string login, string key, int quantity, bool bound, string? reference = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "Quantity must be positive.");
        }

        var cfg = this.Configuration ?? new JewelBankConfiguration();
        var id = string.IsNullOrWhiteSpace(reference) ? Guid.NewGuid().ToString("N") : reference.Trim();
        this.StateStore.Update<JewelBankState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new JewelBankState();
                if (state.PendingWithdrawals.Any(p => string.Equals(p.Id, id, StringComparison.Ordinal))
                    || state.CompletedReferences.Contains(id))
                {
                    return state;
                }

                state.PendingWithdrawals.Add(new PendingJewelWithdrawal
                {
                    Id = id,
                    AccountLogin = login,
                    JewelKey = key,
                    Bound = bound,
                    RemainingQuantity = quantity,
                    CreatedAtUtc = DateTime.UtcNow,
                });
                return state;
            });

        return id;
    }

    /// <summary>Deposits <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) into the account's bank asynchronously.</summary>
    /// <param name="player">The player.</param>
    /// <param name="key">The jewel key.</param>
    /// <param name="quantity">The quantity to deposit.</param>
    /// <param name="bound">Whether to deposit bound jewels only.</param>
    /// <returns>Operation outcome and error code.</returns>
    public ValueTask<(bool Success, string Error)> DepositAsync(Player player, string key, int quantity, bool bound)
        => this.DepositAsync(player, key, quantity, bound, operationReference: null);

    /// <summary>Deposits <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) with optional idempotent replay protection.</summary>
    /// <param name="player">The player.</param>
    /// <param name="key">The jewel key.</param>
    /// <param name="quantity">The quantity to deposit.</param>
    /// <param name="bound">Whether to deposit bound jewels only.</param>
    /// <param name="operationReference">Optional unique operation reference.</param>
    /// <returns>Operation outcome and error code.</returns>
    public ValueTask<(bool Success, string Error)> DepositAsync(Player player, string key, int quantity, bool bound, string? operationReference)
        => player.RunPersistenceExclusiveAsync(async () =>
        {
            var login = player.Account?.LoginName ?? string.Empty;
            var gate = this._accountLocks.GetOrAdd(login, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var result = new BankOpResult();
                await this.DepositCoreAsync(player, key, quantity, bound, operationReference, result).ConfigureAwait(false);
                return (result.Success, result.Error);
            }
            finally
            {
                gate.Release();
            }
        });

    /// <summary>Refuses synchronous execution before mutating any state; callers must use <see cref="DepositAsync(Player, string, int, bool)"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="key">The jewel key.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="bound">Whether bound.</param>
    /// <param name="error">Always <c>asyncOperationRequired</c>.</param>
    /// <returns>Always <c>false</c>.</returns>
    public bool TryDeposit(Player player, string key, int quantity, bool bound, out string error)
    {
        error = "asyncOperationRequired";
        return false;
    }

    /// <summary>Withdraws <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) from the account's bank into inventory asynchronously.</summary>
    /// <param name="player">The player.</param>
    /// <param name="key">The jewel key.</param>
    /// <param name="quantity">The quantity to withdraw.</param>
    /// <param name="bound">Whether to withdraw bound jewels only.</param>
    /// <returns>Operation outcome and error code.</returns>
    public ValueTask<(bool Success, string Error)> WithdrawAsync(Player player, string key, int quantity, bool bound)
        => this.WithdrawAsync(player, key, quantity, bound, operationReference: null);

    /// <summary>Withdraws <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) with optional idempotent replay protection.</summary>
    /// <param name="player">The player.</param>
    /// <param name="key">The jewel key.</param>
    /// <param name="quantity">The quantity to withdraw.</param>
    /// <param name="bound">Whether to withdraw bound jewels only.</param>
    /// <param name="operationReference">Optional unique operation reference.</param>
    /// <returns>Operation outcome and error code.</returns>
    public ValueTask<(bool Success, string Error)> WithdrawAsync(Player player, string key, int quantity, bool bound, string? operationReference)
        => player.RunPersistenceExclusiveAsync(async () =>
        {
            var login = player.Account?.LoginName ?? string.Empty;
            var gate = this._accountLocks.GetOrAdd(login, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var result = new BankOpResult();
                await this.WithdrawCoreAsync(player, key, quantity, bound, operationReference, result).ConfigureAwait(false);
                return (result.Success, result.Error);
            }
            finally
            {
                gate.Release();
            }
        });

    /// <summary>Refuses synchronous execution before mutating any state; callers must use <see cref="WithdrawAsync(Player, string, int, bool)"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="key">The jewel key.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="bound">Whether bound.</param>
    /// <param name="error">Always <c>asyncOperationRequired</c>.</param>
    /// <returns>Always <c>false</c>.</returns>
    public bool TryWithdraw(Player player, string key, int quantity, bool bound, out string error)
    {
        error = "asyncOperationRequired";
        return false;
    }

    /// <summary>Delivers as many queued/website pending jewels as fit in <paramref name="player"/>'s inventory; allowed even in closing mode.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Delivered count, remaining pending count, and optional error code.</returns>
    public ValueTask<(int Delivered, int Remaining, string Error)> ClaimPendingWithdrawalsAsync(Player player)
        => player.RunPersistenceExclusiveAsync(async () =>
        {
            var cfg = this.Configuration ?? new JewelBankConfiguration();
            if (player.Account is not { } account)
            {
                return (0, 0, "invalid");
            }

            var login = account.LoginName;
            var gate = this._accountLocks.GetOrAdd(login, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (player.SavesDisabled)
                {
                    return (0, 0, "savesDisabled");
                }

                if (this.IsAccountFrozen(login))
                {
                    ShowCheckingNotice(player);
                    return (0, this.GetPendingTotal(login), "pendingCheck");
                }

                if (player.HasOfferedItems || player.DuelRoom is not null || !ResetSteps.IsFree(player))
                {
                    return (0, this.GetPendingTotal(login), "tradeOrChaosOpen");
                }

                if (player.Inventory is not Storage inventory)
                {
                    return (0, this.GetPendingTotal(login), "noInventory");
                }

                var state = this.TryReadState() ?? new JewelBankState();
                var entries = state.PendingWithdrawals
                    .Where(p => string.Equals(p.AccountLogin, login, StringComparison.OrdinalIgnoreCase) && p.RemainingQuantity > 0)
                    .ToList();
                if (entries.Count == 0)
                {
                    return (0, 0, string.Empty);
                }

                var deliveredTotal = 0;
                foreach (var entry in entries)
                {
                    var def = cfg.Jewels.FirstOrDefault(j => j.Enabled && string.Equals(j.Key, entry.JewelKey, StringComparison.OrdinalIgnoreCase));
                    var itemDef = def is null ? null : player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == def.Group && i.Number == def.Number);
                    if (def is null || itemDef is null)
                    {
                        continue;
                    }

                    var maxStack = new TemporaryItem { Definition = itemDef }.IsStackable() ? Math.Max(1, (int)itemDef.Durability) : 1;
                    var createdStacks = new List<Item>();
                    var plannedDelivery = 0;
                    var left = entry.RemainingQuantity;
                    while (left > 0)
                    {
                        var chunk = Math.Min(left, maxStack);
                        var item = player.PersistenceContext.CreateNew<Item>();
                        item.Definition = itemDef;
                        item.Durability = chunk;
                        if (entry.Bound)
                        {
                            item.EnsureSerial();
                            player.GameContext.Restrictions.Bind(item);
                        }

                        if (inventory.CheckInvSpace(item) is not { } slot || !inventory.TryAddItem(slot, item))
                        {
                            await this.DeleteItemBestEffortAsync(player, item).ConfigureAwait(false);
                            break;
                        }

                        item.ItemSlot = slot;
                        createdStacks.Add(item);
                        plannedDelivery += chunk;
                        left -= chunk;
                    }

                    if (plannedDelivery == 0)
                    {
                        continue;
                    }

                    var saved = await this.SavePlayerOutcomeAsync(player).ConfigureAwait(false);
                    if (saved is null)
                    {
                        // Unknown commit outcome: keep items, do NOT subtract pending, freeze account until checked.
                        this.FreezeAccount(login, "pendingClaim", entry.JewelKey, plannedDelivery, entry.Bound, 0, entry.Id, player.GameContext.Clock.UtcNow, player.Logger);
                        ShowCheckingNotice(player);
                        return (deliveredTotal, this.GetPendingTotal(login), "pendingCheck");
                    }

                    if (saved is false)
                    {
                        foreach (var created in createdStacks)
                        {
                            inventory.TryRemoveItem(created);
                            await this.DeleteItemBestEffortAsync(player, created).ConfigureAwait(false);
                        }

                        return (deliveredTotal, this.GetPendingTotal(login), "saveFailed");
                    }

                    this.StateStore.Update<JewelBankState>(
                        cfg.FileName,
                        SectionKey,
                        existing =>
                        {
                            var next = existing ?? new JewelBankState();
                            var target = next.PendingWithdrawals.FirstOrDefault(p => string.Equals(p.Id, entry.Id, StringComparison.Ordinal));
                            if (target is not null)
                            {
                                target.RemainingQuantity = Math.Max(0, target.RemainingQuantity - plannedDelivery);
                                if (target.RemainingQuantity == 0)
                                {
                                    next.PendingWithdrawals.Remove(target);
                                    next.CompletedReferences.Add(target.Id);
                                }
                            }

                            return next;
                        });
                    this.RememberCompletedReference(entry.Id, cfg.MaxCompletedReferencesInMemory);

                    foreach (var created in createdStacks)
                    {
                        player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(created));
                        ItemExpirySender.QueueItemExpiry(player, created);
                    }

                    deliveredTotal += plannedDelivery;
                }

                var remainingTotal = this.GetPendingTotal(login);
                if (deliveredTotal > 0 || remainingTotal > 0)
                {
                    player.ShowMessage(() => player.GetText(
                        $"Delivered {deliveredTotal} pending jewel(s); {remainingTotal} remain waiting.",
                        $"Đã nhận {deliveredTotal} ngọc chờ; còn {remainingTotal} ngọc đang chờ chỗ trống."));
                }

                return (deliveredTotal, remainingTotal, string.Empty);
            }
            finally
            {
                gate.Release();
            }
        });

    /// <summary>Gets current balance for <paramref name="key"/> (or <c>bound:&lt;key&gt;</c>).</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="key">The balance key.</param>
    /// <returns>The jewel count.</returns>
    public int GetBalance(string login, string key)
    {
        var state = this.TryReadState();
        return state is not null && state.BalancesByAccount.TryGetValue(login, out var dict)
            ? dict.GetValueOrDefault(key)
            : 0;
    }

    /// <summary>Sends <c>HnmoJewelBankState</c> camelCase JSON via <see cref="IHnmoJewelBankViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="enabled">Whether the bank is enabled.</param>
    /// <param name="eventNotice">Optional action result notice.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendStateAsync(Player player, bool enabled = true, object? eventNotice = null)
    {
        if (!enabled)
        {
            await player.ShowAsync<IHnmoJewelBankViewPlugIn>(v => v.ShowJewelBankAsync("""{"v":1,"enabled":false,"jewels":[],"pending":[],"bagJewels":[]}""", true)).ConfigureAwait(false);
            return;
        }

        var cfg = this.Configuration ?? new JewelBankConfiguration();
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.TryReadState() ?? new JewelBankState();
        state.BalancesByAccount.TryGetValue(login, out var balances);
        var supportsCashShop = SeasonRegistry.Get(player.GameContext.Realm).SupportsCashShop;
        var pending = state.PendingWithdrawals
            .Where(p => string.Equals(p.AccountLogin, login, StringComparison.OrdinalIgnoreCase) && p.RemainingQuantity > 0)
            .Select(p => new
            {
                id = p.Id,
                key = p.JewelKey,
                bound = p.Bound,
                quantity = p.RemainingQuantity,
            })
            .ToArray();

        var payload = new
        {
            v = 1,
            enabled = true,
            allowWebsite = cfg.AllowWebsite,
            closingMode = cfg.ClosingMode,
            frozen = this.IsAccountFrozen(login),
            rules = new
            {
                withdrawZenFee = cfg.WithdrawZenFee,
                depositZenFee = cfg.DepositZenFee,
                safeZoneOnly = cfg.SafeZoneOnly,
                allowClearMasterSkills = cfg.AllowClearMasterSkills,
                clearMasterZen = cfg.ClearMasterZen,
                clearMasterCoins = supportsCashShop ? cfg.ClearMasterCoins : 0,
                clearMasterCoinType = cfg.ClearMasterCoinType.ToString(),
            },
            jewels = cfg.Jewels.Select(j => new
            {
                key = j.Key,
                nameEn = j.NameEn,
                nameVi = j.NameVi,
                group = j.Group,
                number = j.Number,
                enabled = j.Enabled,
                maxCapacity = j.MaxCapacity,
                balance = balances?.GetValueOrDefault(j.Key) ?? 0,
                boundKey = $"bound:{j.Key}",
                boundBalance = balances?.GetValueOrDefault($"bound:{j.Key}") ?? 0,
            }),
            pending,
            history = Array.Empty<object>(),
            bagJewels = Array.Empty<object>(),
            master = new { freePoints = player.SelectedCharacter?.MasterLevelUpPoints ?? 0, spentPoints = 0 },
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoJewelBankViewPlugIn>(v => v.ShowJewelBankAsync(json, true)).ConfigureAwait(false);
    }

    private static void ShowCheckingNotice(Player player)
        => player.ShowMessage(() => player.GetText(
            "Your Jewel Bank action is being checked. Further bank actions are temporarily paused.",
            "Thao tác Ngân hàng Ngọc đang được kiểm tra. Các thao tác tiếp theo tạm dừng."));

    private static int GetPieces(Item item) => item.IsStackable() ? Math.Max(1, (int)item.Durability()) : 1;

    private async ValueTask DepositCoreAsync(Player player, string key, int quantity, bool bound, string? operationReference, BankOpResult result)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new JewelBankConfiguration();
        if (player.Account is not { } account || quantity <= 0)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (player.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        if (this.IsAccountFrozen(account.LoginName))
        {
            ShowCheckingNotice(player);
            result.Error = "pendingCheck";
            result.Success = false;
            return;
        }

        if (cfg.ClosingMode)
        {
            player.ShowMessage(() => player.GetText(
                "Jewel Bank deposits are closed. You can still claim pending withdrawals.",
                "Ngân hàng Ngọc đã tạm đóng nhận gửi. Bạn vẫn có thể nhận các khoản rút đang chờ."));
            result.Error = "closingMode";
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (player.HasOfferedItems || player.DuelRoom is not null || !ResetSteps.IsFree(player))
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        var opRef = string.IsNullOrWhiteSpace(operationReference) ? null : operationReference.Trim();
        var currentState = this.TryReadState();
        if (opRef is not null && this.IsReferenceCompleted(opRef, currentState))
        {
            result.Error = "duplicateOperation";
            result.Success = false;
            return;
        }

        var def = cfg.Jewels.FirstOrDefault(j => j.Enabled && string.Equals(j.Key, key, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            result.Error = "unknownJewel";
            result.Success = false;
            return;
        }

        if (player.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return;
        }

        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var candidates = inventory.Items
            .Where(i => i.Definition?.Group == def.Group
                && i.Definition?.Number == def.Number
                && i.ExpiresAtUtc is null
                && player.GameContext.Restrictions.IsBound(i) == bound
                && !AntiDupe.DuplicateItemDetector.IsItemFrozen(player, i)
                && (safety is null || !safety.IsItemLocked(player, i)))
            .OrderBy(i => i.ItemSlot)
            .ToList();

        if (candidates.Sum(GetPieces) < quantity)
        {
            result.Error = "notEnoughJewels";
            result.Success = false;
            return;
        }

        var balanceKey = bound ? $"bound:{def.Key}" : def.Key;
        var currentBalance = currentState is not null
            && currentState.BalancesByAccount.TryGetValue(account.LoginName, out var existingBalances)
            ? existingBalances.GetValueOrDefault(balanceKey)
            : 0;
        if ((long)currentBalance + quantity > def.MaxCapacity)
        {
            result.Error = "capacityExceeded";
            result.Success = false;
            return;
        }

        var zenFee = (int)Math.Min(int.MaxValue, Math.Max(0, cfg.DepositZenFee));
        if (zenFee > 0 && !player.TryRemoveMoney(zenFee))
        {
            result.Error = "notEnoughZen";
            result.Success = false;
            return;
        }

        // Remove real jewels from inventory BEFORE crediting the bank.
        var remaining = quantity;
        var removedItems = new List<(Item Item, byte Slot)>();
        var decrementedStacks = new List<(Item Item, double OldDurability)>();
        foreach (var item in candidates)
        {
            if (remaining <= 0)
            {
                break;
            }

            var pieces = GetPieces(item);
            if (item.IsStackable() && pieces > remaining)
            {
                decrementedStacks.Add((item, item.Durability));
                item.Durability -= remaining;
                remaining = 0;
            }
            else if (inventory.TryRemoveItem(item))
            {
                removedItems.Add((item, item.ItemSlot));
                remaining -= pieces;
            }
        }

        if (remaining > 0)
        {
            var overflow = this.RestoreInventory(player, inventory, decrementedStacks, removedItems, bound);
            if (overflow > 0)
            {
                this.CreditOverflowIgnoringCap(account.LoginName, balanceKey, overflow);
            }

            RefundFee();
            result.Error = "notEnoughJewels";
            result.Success = false;
            return;
        }

        // Persist player state BEFORE writing the bank file so a mid-crash cannot duplicate jewels.
        bool? saved;
        try
        {
            saved = await this.SavePlayerOutcomeAsync(player).ConfigureAwait(false);
        }
        catch
        {
            this.FreezeAccount(account.LoginName, "deposit", def.Key, quantity, bound, zenFee, opRef, player.GameContext.Clock.UtcNow, player.Logger);
            ShowCheckingNotice(player);
            result.Error = "pendingCheck";
            result.Success = false;
            return;
        }

        if (saved is null)
        {
            // Unknown commit outcome: never roll back, never double-credit; freeze until reconciled from DB proof.
            this.FreezeAccount(account.LoginName, "deposit", def.Key, quantity, bound, zenFee, opRef, player.GameContext.Clock.UtcNow, player.Logger);
            ShowCheckingNotice(player);
            result.Error = "pendingCheck";
            result.Success = false;
            return;
        }

        if (saved is false)
        {
            var overflow = this.RestoreInventory(player, inventory, decrementedStacks, removedItems, bound);
            if (overflow > 0)
            {
                this.CreditOverflowIgnoringCap(account.LoginName, balanceKey, overflow);
            }

            RefundFee();
            result.Error = "saveFailed";
            result.Success = false;
            return;
        }

        var ok = false;
        var duplicate = false;
        try
        {
            this.StateStore.Update<JewelBankState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new JewelBankState();
                    if (opRef is not null && state.CompletedReferences.Contains(opRef))
                    {
                        duplicate = true;
                        return state;
                    }

                    if (!state.BalancesByAccount.TryGetValue(account.LoginName, out var balances))
                    {
                        balances = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        state.BalancesByAccount[account.LoginName] = balances;
                    }

                    var current = balances.GetValueOrDefault(balanceKey);
                    if ((long)current + quantity > def.MaxCapacity)
                    {
                        return state;
                    }

                    balances[balanceKey] = current + quantity;
                    if (opRef is not null)
                    {
                        state.CompletedReferences.Add(opRef);
                    }

                    ok = true;
                    return state;
                });
        }
#pragma warning disable CA1031 // Player save already committed; freeze account instead of rolling back and risking double credit.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "Jewel Bank state write failed after player save for {Login}; freezing account pending check.", account.LoginName);
            this.FreezeAccount(account.LoginName, "deposit", def.Key, quantity, bound, zenFee, opRef, player.GameContext.Clock.UtcNow, player.Logger);
            ShowCheckingNotice(player);
            result.Error = "pendingCheck";
            result.Success = false;
            return;
        }

        if (duplicate)
        {
            var overflow = this.RestoreInventory(player, inventory, decrementedStacks, removedItems, bound);
            if (overflow > 0)
            {
                this.CreditOverflowIgnoringCap(account.LoginName, balanceKey, overflow);
            }

            RefundFee();
            await this.TrySaveBestEffortAsync(player).ConfigureAwait(false);
            result.Error = "duplicateOperation";
            result.Success = false;
            return;
        }

        if (!ok)
        {
            // Definitively refused (for example bank filled meanwhile): refund fee and restore jewels; overflow goes to bank ignoring cap.
            var overflow = this.RestoreInventory(player, inventory, decrementedStacks, removedItems, bound);
            if (overflow > 0)
            {
                this.CreditOverflowIgnoringCap(account.LoginName, balanceKey, overflow);
                player.ShowMessage(() => player.GetText(
                    $"Deposit cancelled; {overflow} jewel(s) were stored in your bank because your inventory was full.",
                    $"Hủy gửi ngọc; {overflow} ngọc đã được giữ trong Ngân hàng vì túi đồ đã đầy."));
            }

            RefundFee();
            await this.TrySaveBestEffortAsync(player).ConfigureAwait(false);
            result.Error = "capacityExceeded";
            result.Success = false;
            return;
        }

        foreach (var (_, slot) in removedItems)
        {
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        }

        foreach (var (stackItem, _) in decrementedStacks)
        {
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(stackItem, false));
        }

        if (zenFee > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        if (opRef is not null)
        {
            this.RememberCompletedReference(opRef, cfg.MaxCompletedReferencesInMemory);
        }

        result.Success = true;
        return;

        void RefundFee()
        {
            if (zenFee > 0 && !player.TryAddMoney(zenFee))
            {
                player.Logger.LogWarning("Could not refund {Fee} Zen deposit fee to {Login} (Zen limit).", zenFee, account.LoginName);
                player.ShowMessage(() => player.GetText(
                    $"Your {zenFee:N0} Zen deposit fee could not be refunded because your Zen is at the limit.",
                    $"Không thể hoàn {zenFee:N0} Zen phí gửi do đã đạt giới hạn Zen."));
            }
        }
    }

    private async ValueTask WithdrawCoreAsync(Player player, string key, int quantity, bool bound, string? operationReference, BankOpResult result)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new JewelBankConfiguration();
        if (player.Account is not { } account || quantity <= 0)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (player.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        if (this.IsAccountFrozen(account.LoginName))
        {
            ShowCheckingNotice(player);
            result.Error = "pendingCheck";
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (player.HasOfferedItems || player.DuelRoom is not null || !ResetSteps.IsFree(player))
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        var opRef = string.IsNullOrWhiteSpace(operationReference) ? null : operationReference.Trim();
        var currentState = this.TryReadState();
        if (opRef is not null && this.IsReferenceCompleted(opRef, currentState))
        {
            result.Error = "duplicateOperation";
            result.Success = false;
            return;
        }

        var def = cfg.Jewels.FirstOrDefault(j => j.Enabled && string.Equals(j.Key, key, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            result.Error = "unknownJewel";
            result.Success = false;
            return;
        }

        if (player.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return;
        }

        var itemDef = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == def.Group && i.Number == def.Number);
        if (itemDef is null)
        {
            result.Error = "unknownJewel";
            result.Success = false;
            return;
        }

        var balanceKey = bound ? $"bound:{def.Key}" : def.Key;
        var currentBalance = this.GetBalance(account.LoginName, balanceKey);
        if (currentBalance < quantity)
        {
            result.Error = "notEnoughBalance";
            result.Success = false;
            return;
        }

        var zenFee = (int)Math.Min(int.MaxValue, Math.Max(0, cfg.WithdrawZenFee));
        if (zenFee > 0 && player.Money < zenFee)
        {
            result.Error = "notEnoughZen";
            result.Success = false;
            return;
        }

        // Check how many slots are needed before mutating bank balance; record binding marker BEFORE commit.
        var maxStack = new TemporaryItem { Definition = itemDef }.IsStackable() ? Math.Max(1, (int)itemDef.Durability) : 1;
        var stacks = new List<Item>();
        var remaining = quantity;
        while (remaining > 0)
        {
            var chunk = Math.Min(remaining, maxStack);
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = itemDef;
            item.Durability = chunk;
            if (bound)
            {
                item.EnsureSerial();
                player.GameContext.Restrictions.Bind(item);
            }

            if (inventory.CheckInvSpace(item) is not { } slot || !inventory.TryAddItem(slot, item))
            {
                foreach (var created in stacks)
                {
                    inventory.TryRemoveItem(created);
                    await this.DeleteItemBestEffortAsync(player, created).ConfigureAwait(false);
                }

                await this.DeleteItemBestEffortAsync(player, item).ConfigureAwait(false);
                result.Error = "noSpace";
                result.Success = false;
                return;
            }

            item.ItemSlot = slot;
            stacks.Add(item);
            remaining -= chunk;
        }

        // Deduct bank balance FIRST so a failed balance check never creates free jewels.
        var deducted = false;
        var duplicate = false;
        this.StateStore.Update<JewelBankState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new JewelBankState();
                if (opRef is not null && state.CompletedReferences.Contains(opRef))
                {
                    duplicate = true;
                    return state;
                }

                if (!state.BalancesByAccount.TryGetValue(account.LoginName, out var balances))
                {
                    return state;
                }

                var current = balances.GetValueOrDefault(balanceKey);
                if (current < quantity)
                {
                    return state;
                }

                balances[balanceKey] = current - quantity;
                if (opRef is not null)
                {
                    state.CompletedReferences.Add(opRef);
                }

                deducted = true;
                return state;
            });

        if (duplicate)
        {
            await RollbackInventoryAsync().ConfigureAwait(false);
            result.Error = "duplicateOperation";
            result.Success = false;
            return;
        }

        if (!deducted)
        {
            await RollbackInventoryAsync().ConfigureAwait(false);
            result.Error = "notEnoughBalance";
            result.Success = false;
            return;
        }

        if (zenFee > 0 && !player.TryRemoveMoney(zenFee))
        {
            await RollbackInventoryAsync().ConfigureAwait(false);
            RefundBank();
            result.Error = "notEnoughZen";
            result.Success = false;
            return;
        }

        bool? saved;
        try
        {
            saved = await this.SavePlayerOutcomeAsync(player).ConfigureAwait(false);
        }
        catch
        {
            // Unknown outcome: never roll back bag or refund bank (risking double jewels); freeze account.
            this.FreezeAccount(account.LoginName, "withdraw", def.Key, quantity, bound, zenFee, opRef, player.GameContext.Clock.UtcNow, player.Logger);
            ShowCheckingNotice(player);
            result.Error = "pendingCheck";
            result.Success = false;
            return;
        }

        if (saved is null)
        {
            this.FreezeAccount(account.LoginName, "withdraw", def.Key, quantity, bound, zenFee, opRef, player.GameContext.Clock.UtcNow, player.Logger);
            ShowCheckingNotice(player);
            result.Error = "pendingCheck";
            result.Success = false;
            return;
        }

        if (saved is false)
        {
            await RollbackInventoryAsync().ConfigureAwait(false);
            if (zenFee > 0)
            {
                player.TryAddMoney(zenFee);
            }

            RefundBank();
            player.ShowMessage(() => player.GetText(
                "Withdrawal failed; your jewels and fee were returned to your Jewel Bank.",
                "Rút ngọc thất bại; ngọc và phí đã được hoàn lại vào Ngân hàng Ngọc."));
            result.Error = "saveFailed";
            result.Success = false;
            return;
        }

        foreach (var created in stacks)
        {
            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(created));
            ItemExpirySender.QueueItemExpiry(player, created);
        }

        if (zenFee > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        if (opRef is not null)
        {
            this.RememberCompletedReference(opRef, cfg.MaxCompletedReferencesInMemory);
        }

        result.Success = true;
        return;

        async ValueTask RollbackInventoryAsync()
        {
            foreach (var created in stacks)
            {
                inventory.TryRemoveItem(created);
                await this.DeleteItemBestEffortAsync(player, created).ConfigureAwait(false);
            }
        }

        void RefundBank()
        {
            this.StateStore.Update<JewelBankState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new JewelBankState();
                    if (!state.BalancesByAccount.TryGetValue(account.LoginName, out var balances))
                    {
                        balances = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        state.BalancesByAccount[account.LoginName] = balances;
                    }

                    balances[balanceKey] = balances.GetValueOrDefault(balanceKey) + quantity;
                    if (opRef is not null)
                    {
                        state.CompletedReferences.Remove(opRef);
                    }

                    return state;
                });
            if (opRef is not null)
            {
                this.ForgetCompletedReference(opRef);
            }
        }
    }

    private bool IsReferenceCompleted(string opRef, JewelBankState? durableState)
    {
        lock (this._referenceCacheLock)
        {
            if (this._recentReferenceSet.Contains(opRef))
            {
                return true;
            }
        }

        // Durable state always decides even after eviction from the bounded in-memory cache or restart.
        return durableState?.CompletedReferences.Contains(opRef) is true;
    }

    private void RememberCompletedReference(string opRef, int maxInMemory)
    {
        var cap = Math.Max(0, maxInMemory);
        lock (this._referenceCacheLock)
        {
            if (cap == 0)
            {
                this._recentReferenceSet.Clear();
                this._recentReferenceOrder.Clear();
                return;
            }

            if (!this._recentReferenceSet.Add(opRef))
            {
                return;
            }

            this._recentReferenceOrder.Enqueue(opRef);
            while (this._recentReferenceOrder.Count > cap)
            {
                var evicted = this._recentReferenceOrder.Dequeue();
                this._recentReferenceSet.Remove(evicted);
            }
        }
    }

    private void ForgetCompletedReference(string opRef)
    {
        lock (this._referenceCacheLock)
        {
            if (!this._recentReferenceSet.Remove(opRef))
            {
                return;
            }

            var remaining = this._recentReferenceOrder.Where(x => !string.Equals(x, opRef, StringComparison.Ordinal)).ToList();
            this._recentReferenceOrder.Clear();
            foreach (var r in remaining)
            {
                this._recentReferenceOrder.Enqueue(r);
            }
        }
    }

    private int RestoreInventory(
        Player player,
        Storage inventory,
        IReadOnlyList<(Item Item, double OldDurability)> decrementedStacks,
        IReadOnlyList<(Item Item, byte Slot)> removedItems,
        bool bound)
    {
        foreach (var (stackItem, oldDurability) in decrementedStacks)
        {
            stackItem.Durability = oldDurability;
            if (bound)
            {
                stackItem.EnsureSerial();
                player.GameContext.Restrictions.Bind(stackItem);
            }
        }

        var overflowPieces = 0;
        foreach (var (removedItem, slot) in removedItems)
        {
            if (bound)
            {
                removedItem.EnsureSerial();
                player.GameContext.Restrictions.Bind(removedItem);
            }

            if (inventory.TryAddItem(slot, removedItem))
            {
                continue;
            }

            if (inventory.CheckInvSpace(removedItem) is { } altSlot && inventory.TryAddItem(altSlot, removedItem))
            {
                removedItem.ItemSlot = altSlot;
                continue;
            }

            overflowPieces += GetPieces(removedItem);
        }

        return overflowPieces;
    }

    private void CreditOverflowIgnoringCap(string login, string balanceKey, int pieces)
    {
        if (pieces <= 0)
        {
            return;
        }

        var cfg = this.Configuration ?? new JewelBankConfiguration();
        this.StateStore.Update<JewelBankState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new JewelBankState();
                if (!state.BalancesByAccount.TryGetValue(login, out var balances))
                {
                    balances = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    state.BalancesByAccount[login] = balances;
                }

                // Intentionally ignores MaxCapacity so zero jewels are ever lost on a full-bag rollback.
                balances[balanceKey] = balances.GetValueOrDefault(balanceKey) + pieces;
                return state;
            });
    }

    private void FreezeAccount(string login, string kind, string jewelKey, int quantity, bool bound, int fee, string? opRef, DateTime createdAtUtc, ILogger? logger = null)
    {
        var record = new FrozenBankOperation
        {
            OpId = opRef ?? Guid.NewGuid().ToString("N"),
            Kind = kind,
            JewelKey = jewelKey,
            Quantity = quantity,
            Bound = bound,
            Fee = fee,
            CreatedAtUtc = createdAtUtc.ToUniversalTime(),
        };
        this._frozenInMemory[login] = record;
        this._pendingFreezeWrites[login] = record;

        try
        {
            var cfg = this.Configuration ?? new JewelBankConfiguration();
            this.StateStore.Update<JewelBankState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new JewelBankState();
                    state.FrozenAccounts[login] = record;
                    return state;
                });
            this._pendingFreezeWrites.TryRemove(new KeyValuePair<string, FrozenBankOperation>(login, record));
        }
#pragma warning disable CA1031 // In-memory freeze protects this process while queued for retry until StateStore confirms persistence.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            (logger ?? this.Logger)?.LogError(ex, "Could not persist Jewel Bank freeze for account {Login}; keeping frozen in memory and queued for retry.", login);
        }
    }

    private int GetPendingTotal(string login)
    {
        var state = this.TryReadState();
        return state is null
            ? 0
            : state.PendingWithdrawals
                .Where(p => string.Equals(p.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
                .Sum(p => p.RemainingQuantity);
    }

    private JewelBankState? TryReadState()
    {
        try
        {
            var cfg = this.Configuration ?? new JewelBankConfiguration();
            return this.StateStore.Read<JewelBankState>(cfg.FileName, SectionKey);
        }
#pragma warning disable CA1031 // Reads are best-effort when checking freeze state while store is failing.
        catch
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private async ValueTask<bool?> SavePlayerOutcomeAsync(Player player)
    {
        if (player.SavesDisabled)
        {
            return false;
        }

        if (this.SavePlayerOutcome is { } outcomeSave)
        {
            return await outcomeSave(player).ConfigureAwait(false);
        }

        if (this.SavePlayer is { } customSave)
        {
            return customSave(player);
        }

        return await player.TrySaveProgressAsync().ConfigureAwait(false);
    }

    private async ValueTask DeleteItemBestEffortAsync(Player player, Item item)
    {
        try
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Rollback error must not mask the original withdraw result.
        catch
#pragma warning restore CA1031
        {
        }
    }

    private async ValueTask TrySaveBestEffortAsync(Player player)
    {
        try
        {
            _ = await this.SavePlayerOutcomeAsync(player).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Original refusal result takes precedence.
        catch
#pragma warning restore CA1031
        {
        }
    }

    /// <summary>Persistent Jewel Bank state section.</summary>
    public sealed class JewelBankState
    {
        public Dictionary<string, Dictionary<string, int>> BalancesByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, FrozenBankOperation> FrozenAccounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<PendingJewelWithdrawal> PendingWithdrawals { get; set; } = [];

        public HashSet<string> CompletedReferences { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Durable marker freezing an account after an unknown commit outcome until reconciled from DB proof.</summary>
    public sealed class FrozenBankOperation
    {
        public string OpId { get; set; } = string.Empty;

        public string Kind { get; set; } = string.Empty;

        public string JewelKey { get; set; } = string.Empty;

        public int Quantity { get; set; }

        public bool Bound { get; set; }

        public int Fee { get; set; }

        public DateTime CreatedAtUtc { get; set; }
    }

    /// <summary>Queued/website withdrawal waiting for inventory space.</summary>
    public sealed class PendingJewelWithdrawal
    {
        public string Id { get; set; } = string.Empty;

        public string AccountLogin { get; set; } = string.Empty;

        public string JewelKey { get; set; } = string.Empty;

        public bool Bound { get; set; }

        public int RemainingQuantity { get; set; }

        public DateTime CreatedAtUtc { get; set; }
    }

    private sealed class BankOpResult
    {
        public bool Success { get; set; }

        public string Error { get; set; } = string.Empty;
    }
}
