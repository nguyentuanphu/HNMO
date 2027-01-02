// <copyright file="GiftCodesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using Microsoft.Extensions.Logging;

/// <summary>Manages promotional gift codes, rate limiting, claim logs, and in-game/website redemptions.</summary>
[Guid("6b2e9f41-3c7d-4a85-b1e0-92d4f57a6c13")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GiftCodesPlugIn_Name), Description = nameof(PlugInResources.GiftCodesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GiftCodesPlugIn : IFeaturePlugIn, IPlayerStateChangedPlugIn, ISupportCustomConfiguration<GiftCodesConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>State store section key for gift codes and owed rewards.</summary>
    public const string SectionKey = "giftCodes";
    private readonly SemaphoreSlim _claimGate = new(1, 1);

    /// <inheritdoc />
    public GiftCodesConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the persistent state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new GiftCodesConfiguration();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        => previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld
            ? this.SendStateAsync(player, requested: false)
            : default;

    /// <summary>Creates or updates a gift code definition in the state store.</summary>
    /// <param name="definition">The gift code definition.</param>
    public void UpsertCode(GiftCodeDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var normalized = NormalizeCode(definition.Code);
        if (string.IsNullOrEmpty(normalized))
        {
            throw new ArgumentException("Gift code cannot be empty.", nameof(definition));
        }

        definition.Code = normalized;
        var settings = this.Configuration ??= new();
        this.StateStore.Update<GiftCodesState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.Codes[normalized] = definition;
            return next;
        });
    }

    /// <summary>Attempts to redeem <paramref name="rawCode"/> for <paramref name="player"/>.</summary>
    /// <param name="player">The redeeming player.</param>
    /// <param name="rawCode">The entered code.</param>
    /// <param name="source">Redemption channel (<c>ingame</c> or <c>website</c>).</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> TryRedeemAsync(Player player, string? rawCode, string source = "ingame")
    {
        var settings = this.Configuration ??= new();
        var isWebsite = string.Equals(source, "website", StringComparison.OrdinalIgnoreCase);
        if (isWebsite && !settings.AllowWebsite)
        {
            var webDisabled = player.GetText("Website gift code redemption is disabled.", "Nhận gift code trên web đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, webDisabled).ConfigureAwait(false);
            return (false, webDisabled);
        }

        if (player.Account is not { } account || player.SelectedCharacter is not { } character)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        var codeKey = NormalizeCode(rawCode);
        if (string.IsNullOrEmpty(codeKey))
        {
            var usage = player.GetText("Usage: /code CODE", "Cách dùng: /code MÃ");
            await this.SendStateAsync(player, requested: true, success: false, usage).ConfigureAwait(false);
            return (false, usage);
        }

        await this._claimGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(async () =>
            {
                var now = player.GameContext.Clock.UtcNow;
                var state = this.StateStore.Read<GiftCodesState>(settings.FileName, SectionKey) ?? new();

                if (this.IsRateLimited(state, account.LoginName, now, settings))
                {
                    var limited = player.GetText(
                        $"Too many invalid gift codes. Try again in {settings.WrongTriesWindowMinutes} minutes.",
                        $"Nhập sai gift code quá nhiều lần. Vui lòng thử lại sau {settings.WrongTriesWindowMinutes} phút.");
                    await this.SendStateAsync(player, requested: true, success: false, limited).ConfigureAwait(false);
                    return (false, limited);
                }

                if (!state.Codes.TryGetValue(codeKey, out var entry) || !entry.Enabled)
                {
                    this.RecordWrongAttempt(settings, account.LoginName, now);
                    var invalid = player.GetText($"Gift code '{codeKey}' does not exist or is inactive.", $"Gift code '{codeKey}' không tồn tại hoặc đã khóa.");
                    await this.SendStateAsync(player, requested: true, success: false, invalid).ConfigureAwait(false);
                    return (false, invalid);
                }

                if (entry.StartsAtUtc is { } starts && now < starts)
                {
                    var early = player.GetText($"Gift code '{codeKey}' is not active yet.", $"Gift code '{codeKey}' chưa đến giờ sử dụng.");
                    await this.SendStateAsync(player, requested: true, success: false, early).ConfigureAwait(false);
                    return (false, early);
                }

                if (entry.ExpiresAtUtc is { } expires && now > expires)
                {
                    var expired = player.GetText($"Gift code '{codeKey}' has expired.", $"Gift code '{codeKey}' đã hết hạn.");
                    await this.SendStateAsync(player, requested: true, success: false, expired).ConfigureAwait(false);
                    return (false, expired);
                }

                var level = (int)(player.Attributes?[Stats.Level] ?? 1);
                var resets = (int)(player.Attributes?[Stats.Resets] ?? 0);
                if (level < entry.MinLevel || resets < entry.MinResets)
                {
                    var req = player.GetText(
                        $"Gift code '{codeKey}' requires Level {entry.MinLevel} and {entry.MinResets} resets.",
                        $"Gift code '{codeKey}' yêu cầu Cấp {entry.MinLevel} và {entry.MinResets} reset.");
                    await this.SendStateAsync(player, requested: true, success: false, req).ConfigureAwait(false);
                    return (false, req);
                }

                var accountKey = BuildAccountClaimKey(codeKey, account.LoginName);
                var deferParcel = isWebsite && (entry.Zen > 0 || entry.Items.Count > 0);
                var reservedSeq = 0;
                var owedId = string.Empty;
                string? capError = null;
                this.StateStore.Update<GiftCodesState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    var totalClaims = GetTotalClaims(next, codeKey);
                    if (entry.MaxTotalClaims > 0 && totalClaims >= entry.MaxTotalClaims)
                    {
                        capError = player.GetText($"Gift code '{codeKey}' has reached its maximum redemptions.", $"Gift code '{codeKey}' đã hết lượt nhận.");
                        return next;
                    }

                    var accountClaims = GetAccountClaims(next, codeKey, account.LoginName);
                    var perAccountCap = entry.MaxClaimsPerAccount > 0 ? entry.MaxClaimsPerAccount : 1;
                    if (accountClaims >= perAccountCap)
                    {
                        capError = player.GetText($"You have already redeemed gift code '{codeKey}'.", $"Tài khoản của bạn đã nhận gift code '{codeKey}' rồi.");
                        return next;
                    }

                    reservedSeq = accountClaims + 1;
                    owedId = $"{codeKey}:{reservedSeq}";
                    next.TotalClaimsByCode[codeKey] = totalClaims + 1;
                    next.AccountClaimsByKey[accountKey] = reservedSeq;

                    if (deferParcel)
                    {
                        if (!next.OwedByAccount.TryGetValue(account.LoginName, out var owedList))
                        {
                            owedList = [];
                            next.OwedByAccount[account.LoginName] = owedList;
                        }

                        owedList.Add(new OwedGiftCodeReward
                        {
                            Id = owedId,
                            Code = codeKey,
                            Zen = entry.Zen,
                            Items = [.. entry.Items],
                        });
                    }

                    return next;
                });

                if (capError is not null)
                {
                    await this.SendStateAsync(player, requested: true, success: false, capError).ConfigureAwait(false);
                    return (false, capError);
                }

                var coinRef = $"giftcode:{codeKey}:{account.LoginName}:{reservedSeq}";
                var outcome = deferParcel
                    ? (entry.Coins <= 0
                        ? RewardGrantOutcome.Granted
                        : await HnmoRewardHelper.TryGrantRewardsDetailedAsync(player, 0, entry.Coins, entry.CoinType, null, coinRef, $"Gift code {codeKey}").ConfigureAwait(false))
                    : await HnmoRewardHelper.TryGrantRewardsDetailedAsync(player, entry.Zen, entry.Coins, entry.CoinType, entry.Items, coinRef, $"Gift code {codeKey}").ConfigureAwait(false);

                if (outcome is not (RewardGrantOutcome.Granted or RewardGrantOutcome.GoodsGrantedCoinsWaiting))
                {
                    if (!player.SavesDisabled)
                    {
                        this.StateStore.Update<GiftCodesState>(settings.FileName, SectionKey, current =>
                        {
                            var next = current ?? new();
                            if (next.TotalClaimsByCode.TryGetValue(codeKey, out var t) && t > 0)
                            {
                                next.TotalClaimsByCode[codeKey] = t - 1;
                            }

                            if (next.AccountClaimsByKey.TryGetValue(accountKey, out var a) && a > 0)
                            {
                                next.AccountClaimsByKey[accountKey] = a - 1;
                            }

                            if (deferParcel && next.OwedByAccount.TryGetValue(account.LoginName, out var owedList))
                            {
                                owedList.RemoveAll(x => string.Equals(x.Id, owedId, StringComparison.Ordinal));
                                if (owedList.Count == 0)
                                {
                                    next.OwedByAccount.Remove(account.LoginName);
                                }
                            }

                            return next;
                        });
                    }

                    var error = outcome switch
                    {
                        RewardGrantOutcome.InventoryFull => player.GetText("Make space in your inventory before redeeming this gift code.", "Hãy dọn trống hành trang trước khi nhận gift code này."),
                        RewardGrantOutcome.ZenLimit => player.GetText("Zen limit reached. Free some Zen before redeeming this gift code.", "Đã đạt giới hạn Zen. Hãy giảm bớt Zen trước khi nhận gift code này."),
                        RewardGrantOutcome.CoinLimit => player.GetText("Coin balance limit reached. Spend some coins before redeeming this gift code.", "Đã đạt giới hạn xu. Hãy chi bớt xu trước khi nhận gift code này."),
                        RewardGrantOutcome.CoinAlreadyGranted => player.GetText("This gift code coin grant was already issued.", "Xu thưởng của gift code này đã được cấp trước đó."),
                        RewardGrantOutcome.SaveUnknown => player.GetText("Could not confirm saving your gift code reward. Please relog before retrying.", "Không thể xác nhận việc lưu phần thưởng gift code. Vui lòng đăng nhập lại trước khi thử lại."),
                        RewardGrantOutcome.SaveFailed => player.GetText("Failed to save your gift code reward. Please try again later.", "Lưu phần thưởng gift code thất bại. Vui lòng thử lại sau."),
                        _ => player.GetText("Could not redeem this gift code right now.", "Không thể nhận gift code này lúc này."),
                    };
                    await this.SendStateAsync(player, requested: true, success: false, error).ConfigureAwait(false);
                    return (false, error);
                }

                this.StateStore.Update<GiftCodesState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    next.WrongAttemptsByAccount.Remove(account.LoginName);

                    next.Claims.Add(new GiftCodeClaimRecord
                    {
                        Code = codeKey,
                        AccountName = account.LoginName,
                        CharacterName = character.Name,
                        ClaimedAtUtc = now,
                        Source = source,
                    });

                    var keep = Math.Max(1, settings.LogKept);
                    if (next.Claims.Count > keep)
                    {
                        PreserveCountersBeforeTrim(next);
                        next.Claims.RemoveRange(0, next.Claims.Count - keep);
                    }

                    return next;
                });

                var ok = outcome == RewardGrantOutcome.GoodsGrantedCoinsWaiting
                    ? (deferParcel
                        ? player.GetText(
                            $"Redeemed gift code '{codeKey}'! Pending Zen/items are owed and coins are waiting until the shop is back on.",
                            $"Đã nhận gift code '{codeKey}'! Zen/vật phẩm đang chờ nhận và phần xu đang chờ đến khi cửa hàng mở lại.")
                        : player.GetText(
                            $"Redeemed gift code '{codeKey}'! Your items/Zen were delivered; the coins are waiting until the shop is back on.",
                            $"Đã nhận gift code '{codeKey}'! Vật phẩm/Zen đã được trao; phần xu đang chờ đến khi cửa hàng mở lại."))
                    : deferParcel
                        ? player.GetText(
                            $"Redeemed gift code '{codeKey}'! Pending Zen/items are owed and can be claimed in-game.",
                            $"Đã nhận gift code '{codeKey}'! Zen/vật phẩm đang chờ nhận trong game.")
                        : player.GetText($"Redeemed gift code '{codeKey}'!", $"Đã nhận thành công gift code '{codeKey}'!");
                await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
                return (true, ok);
            }).ConfigureAwait(false);
        }
        finally
        {
            this._claimGate.Release();
        }
    }

    /// <summary>Delivers owed Zen and item rewards from website redemptions into <paramref name="player"/>'s inventory.</summary>
    /// <param name="player">The player.</param>
    /// <param name="code">Optional specific code filter.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> ClaimOwedAsync(Player player, string? code = null)
    {
        var settings = this.Configuration ??= new();
        if (player.Account is not { } account || player.SelectedCharacter is null)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        await this._claimGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(async () =>
            {
                var codeFilter = string.IsNullOrWhiteSpace(code) ? null : NormalizeCode(code);
                var snapshot = this.StateStore.Read<GiftCodesState>(settings.FileName, SectionKey) ?? new();
                var hadAnyOwed = snapshot.OwedByAccount.TryGetValue(account.LoginName, out var owedList) && owedList.Count > 0;
                var targets = hadAnyOwed
                    ? owedList!.Where(o => codeFilter is null || string.Equals(o.Code, codeFilter, StringComparison.OrdinalIgnoreCase)).ToList()
                    : [];

                if (!hadAnyOwed)
                {
                    var none = player.GetText("You have no pending gift code items or Zen to claim.", "Bạn không có vật phẩm hoặc Zen từ gift code đang chờ nhận.");
                    await this.SendStateAsync(player, requested: true, success: false, none).ConfigureAwait(false);
                    return (false, none);
                }

                if (targets.Count == 0)
                {
                    var none = player.GetText("No matching pending gift code rewards found.", "Không tìm thấy phần thưởng gift code đang chờ phù hợp.");
                    await this.SendStateAsync(player, requested: true, success: false, none).ConfigureAwait(false);
                    return (false, none);
                }

                var deliveredCount = 0;
                var remainingCount = 0;
                var skippedInProgress = 0;
                RewardGrantOutcome? lastFailureOutcome = null;
                for (var i = 0; i < targets.Count; i++)
                {
                    var owed = targets[i];

                    // Step 1 (mark): keep the owed entry intact and persist an account-scoped in-progress marker BEFORE delivery.
                    var inProgressKey = BuildInProgressOwedKey(account.LoginName, owed.Id);
                    var marked = false;
                    var alreadyInProgress = false;
                    try
                    {
                        this.StateStore.Update<GiftCodesState>(settings.FileName, SectionKey, current =>
                        {
                            var next = current ?? new();
                            next.InProgressOwedIds ??= new(StringComparer.Ordinal);
                            if (!next.OwedByAccount.TryGetValue(account.LoginName, out var list)
                                || !list.Any(x => string.Equals(x.Id, owed.Id, StringComparison.Ordinal)))
                            {
                                return next;
                            }

                            // Respect both new account-scoped keys and legacy unscoped bare IDs saved by older builds.
                            if (next.InProgressOwedIds.Contains(inProgressKey) || next.InProgressOwedIds.Contains(owed.Id))
                            {
                                alreadyInProgress = true;
                                return next;
                            }

                            next.InProgressOwedIds.Add(inProgressKey);
                            marked = true;
                            return next;
                        });
                    }
#pragma warning disable CA1031 // Fail closed without delivering if persisting the in-progress mark fails.
                    catch (Exception ex)
#pragma warning restore CA1031
                    {
                        player.Logger.LogWarning(ex, "Could not mark owed gift code reward '{OwedId}' in progress; skipping delivery.", owed.Id);
                        remainingCount = targets.Count - i;
                        break;
                    }

                    if (alreadyInProgress)
                    {
                        skippedInProgress++;
                        remainingCount++;
                        continue;
                    }

                    if (!marked)
                    {
                        continue;
                    }

                    // Step 2 & 3 (deliver + save): only clear the owed entry AFTER saving succeeds.
                    var outcome = await HnmoRewardHelper.TryGrantRewardsDetailedAsync(player, owed.Zen, 0, CashShopCoinType.GoblinPoints, owed.Items).ConfigureAwait(false);
                    if (outcome == RewardGrantOutcome.Granted)
                    {
                        // Step 4 (clear): remove owed entry and this account's in-progress mark only after delivery was saved.
                        this.StateStore.Update<GiftCodesState>(settings.FileName, SectionKey, current =>
                        {
                            var next = current ?? new();
                            if (next.OwedByAccount.TryGetValue(account.LoginName, out var list))
                            {
                                list.RemoveAll(x => string.Equals(x.Id, owed.Id, StringComparison.Ordinal));
                                if (list.Count == 0)
                                {
                                    next.OwedByAccount.Remove(account.LoginName);
                                }
                            }

                            next.InProgressOwedIds?.Remove(inProgressKey);
                            return next;
                        });

                        deliveredCount++;
                    }
                    else if (outcome == RewardGrantOutcome.SaveUnknown || player.SavesDisabled)
                    {
                        // Unknown save outcome: keep BOTH owed entry and in-progress mark so a restart never pays twice.
                        lastFailureOutcome = outcome;
                        remainingCount += targets.Count - i;
                        break;
                    }
                    else
                    {
                        // Clean failure (nothing saved to player): clear this account's in-progress mark while keeping owed entry intact.
                        lastFailureOutcome = outcome;
                        this.StateStore.Update<GiftCodesState>(settings.FileName, SectionKey, current =>
                        {
                            var next = current ?? new();
                            next.InProgressOwedIds?.Remove(inProgressKey);
                            return next;
                        });
                        remainingCount += targets.Count - i;
                        break;
                    }
                }

                if (deliveredCount == 0)
                {
                    var error = skippedInProgress > 0
                        ? player.GetText("A previous gift code claim is recovering; please contact an administrator if it persists.", "Một lượt nhận gift code trước đó đang khôi phục; vui lòng liên hệ quản trị nếu vẫn tiếp diễn.")
                        : lastFailureOutcome switch
                        {
                            RewardGrantOutcome.ZenLimit => player.GetText("Zen limit reached. Free some Zen before claiming pending rewards.", "Đã đạt giới hạn Zen. Hãy giảm bớt Zen trước khi nhận phần thưởng đang chờ."),
                            RewardGrantOutcome.CoinLimit => player.GetText("Coin balance limit reached. Spend some coins before claiming pending rewards.", "Đã đạt giới hạn xu. Hãy chi bớt xu trước khi nhận phần thưởng đang chờ."),
                            RewardGrantOutcome.SaveUnknown => player.GetText("Could not confirm saving your pending gift code reward. Please relog before retrying.", "Không thể xác nhận việc lưu phần thưởng gift code đang chờ. Vui lòng đăng nhập lại trước khi thử lại."),
                            RewardGrantOutcome.SaveFailed => player.GetText("Failed to save your pending gift code reward. Please try again later.", "Lưu phần thưởng gift code đang chờ thất bại. Vui lòng thử lại sau."),
                            _ => player.GetText("Make space in your inventory before claiming pending rewards.", "Hãy dọn trống hành trang trước khi nhận phần thưởng đang chờ."),
                        };
                    await this.SendStateAsync(player, requested: true, success: false, error).ConfigureAwait(false);
                    return (false, error);
                }

                var ok = remainingCount > 0
                    ? player.GetText(
                        $"Claimed {deliveredCount} pending gift code reward(s); {remainingCount} reward(s) remain owed.",
                        $"Đã nhận {deliveredCount} phần thưởng gift code; còn {remainingCount} phần thưởng đang chờ nhận.")
                    : player.GetText($"Claimed {deliveredCount} pending gift code reward(s)!", $"Đã nhận {deliveredCount} phần thưởng gift code!");
                await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
                return (true, ok);
            }).ConfigureAwait(false);
        }
        finally
        {
            this._claimGate.Release();
        }
    }

    /// <summary>Gets recent claim logs.</summary>
    /// <returns>Recorded claim entries.</returns>
    public IReadOnlyList<GiftCodeClaimRecord> GetClaims()
    {
        var settings = this.Configuration ??= new();
        return this.StateStore.Read<GiftCodesState>(settings.FileName, SectionKey)?.Claims ?? [];
    }

    /// <summary>Sends public gift code info and status to <see cref="IHnmoGiftCodesViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<GiftCodesState>(settings.FileName, SectionKey) ?? new();
        var accountName = player.Account?.LoginName ?? string.Empty;
        var now = player.GameContext.Clock.UtcNow;

        var recent = state.Claims
            .Where(c => string.Equals(c.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => c.ClaimedAtUtc)
            .Take(20)
            .Select(c => new
            {
                code = c.Code,
                at = new DateTimeOffset(DateTime.SpecifyKind(c.ClaimedAtUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
                character = c.CharacterName,
                source = c.Source,
            });

        var owed = (state.OwedByAccount.TryGetValue(accountName, out var owedRows) ? owedRows : [])
            .Select(o => new
            {
                code = o.Code,
                zen = o.Zen,
                items = o.Items.Select(i => new
                {
                    group = i.Group,
                    number = i.Number,
                    level = i.Level,
                    count = i.Count,
                    durability = i.Durability,
                    skill = i.Skill,
                    luck = i.Luck,
                    optionLevel = i.OptionLevel,
                    excellentOptions = i.ExcellentOptions,
                }),
            });

        var json = JsonSerializer.Serialize(new
        {
            v = 1,
            on = true,
            website = settings.AllowWebsite,
            owed,
            recent,
            @event = string.IsNullOrEmpty(message) ? null : new
            {
                type = "redeem",
                result = success ? "ok" : "error",
                code = string.Empty,
            },
        });

        return player.InvokeViewPlugInAsync<IHnmoGiftCodesViewPlugIn>(x => x.ShowGiftCodesAsync(json, requested));
    }

    internal static GiftCodesPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<GiftCodesPlugIn>();

    private static string BuildInProgressOwedKey(string accountLogin, string owedId)
        => $"{accountLogin.Trim().ToLowerInvariant()}|{owedId}";

    private static string NormalizeCode(string? raw) => (raw ?? string.Empty).Trim().ToUpperInvariant();

    private static string BuildAccountClaimKey(string codeKey, string accountName)
        => $"{codeKey}\0{accountName}";

    private static int GetTotalClaims(GiftCodesState state, string codeKey)
        => Math.Max(
            state.TotalClaimsByCode.TryGetValue(codeKey, out var count) ? count : 0,
            state.Claims.Count(c => string.Equals(c.Code, codeKey, StringComparison.OrdinalIgnoreCase)));

    private static int GetAccountClaims(GiftCodesState state, string codeKey, string accountName)
        => Math.Max(
            state.AccountClaimsByKey.TryGetValue(BuildAccountClaimKey(codeKey, accountName), out var count) ? count : 0,
            state.Claims.Count(c => string.Equals(c.Code, codeKey, StringComparison.OrdinalIgnoreCase) && string.Equals(c.AccountName, accountName, StringComparison.OrdinalIgnoreCase)));

    private static void PreserveCountersBeforeTrim(GiftCodesState state)
    {
        foreach (var group in state.Claims.GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase))
        {
            var codeKey = NormalizeCode(group.Key);
            var existing = state.TotalClaimsByCode.TryGetValue(codeKey, out var count) ? count : 0;
            state.TotalClaimsByCode[codeKey] = Math.Max(existing, group.Count());
        }

        foreach (var group in state.Claims.GroupBy(c => BuildAccountClaimKey(NormalizeCode(c.Code), c.AccountName), StringComparer.OrdinalIgnoreCase))
        {
            var existing = state.AccountClaimsByKey.TryGetValue(group.Key, out var count) ? count : 0;
            state.AccountClaimsByKey[group.Key] = Math.Max(existing, group.Count());
        }
    }

    private bool IsRateLimited(GiftCodesState state, string accountName, DateTime now, GiftCodesConfiguration settings)
    {
        if (settings.WrongTriesLimit <= 0 || !state.WrongAttemptsByAccount.TryGetValue(accountName, out var attempts))
        {
            return false;
        }

        var cutoff = now.AddMinutes(-Math.Max(1, settings.WrongTriesWindowMinutes));
        return attempts.Count(t => t >= cutoff) >= settings.WrongTriesLimit;
    }

    private void RecordWrongAttempt(GiftCodesConfiguration settings, string accountName, DateTime now)
    {
        var cutoff = now.AddMinutes(-Math.Max(1, settings.WrongTriesWindowMinutes));
        this.StateStore.Update<GiftCodesState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (!next.WrongAttemptsByAccount.TryGetValue(accountName, out var list))
            {
                list = [];
                next.WrongAttemptsByAccount[accountName] = list;
            }

            list.RemoveAll(t => t < cutoff);
            list.Add(now);
            return next;
        });
    }

    /// <summary>Configurable definition of a promotional gift code.</summary>
    public sealed class GiftCodeDefinition
    {
        /// <summary>Gets or sets the uppercase code text.</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Gets or sets a value indicating whether the code can currently be claimed.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether the code appears in the client public code list.</summary>
        public bool IsPublic { get; set; }

        /// <summary>Gets or sets the English title.</summary>
        public string TitleEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese title.</summary>
        public string TitleVi { get; set; } = string.Empty;

        /// <summary>Gets or sets the optional UTC activation timestamp.</summary>
        public DateTime? StartsAtUtc { get; set; }

        /// <summary>Gets or sets the optional UTC expiration timestamp.</summary>
        public DateTime? ExpiresAtUtc { get; set; }

        /// <summary>Gets or sets the total maximum redemptions across all accounts (0 = unlimited).</summary>
        public int MaxTotalClaims { get; set; }

        /// <summary>Gets or sets maximum claims allowed per account (defaults to 1).</summary>
        public int MaxClaimsPerAccount { get; set; } = 1;

        /// <summary>Gets or sets the minimum character level required.</summary>
        public int MinLevel { get; set; }

        /// <summary>Gets or sets the minimum character resets required.</summary>
        public int MinResets { get; set; }

        /// <summary>Gets or sets the Zen reward.</summary>
        public int Zen { get; set; }

        /// <summary>Gets or sets the coin reward.</summary>
        public int Coins { get; set; }

        /// <summary>Gets or sets the coin currency type.</summary>
        public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

        /// <summary>Gets or sets the item rewards.</summary>
        public List<HnmoRewardItemConfig> Items { get; set; } = [];
    }

    /// <summary>Recorded gift code redemption audit entry.</summary>
    public sealed class GiftCodeClaimRecord
    {
        /// <summary>Gets or sets the redeemed code.</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Gets or sets the claiming account login name.</summary>
        public string AccountName { get; set; } = string.Empty;

        /// <summary>Gets or sets the claiming character name.</summary>
        public string CharacterName { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC claim timestamp.</summary>
        public DateTime ClaimedAtUtc { get; set; }

        /// <summary>Gets or sets the claim source channel.</summary>
        public string Source { get; set; } = "ingame";
    }

    private sealed class OwedGiftCodeReward
    {
        public string Id { get; set; } = string.Empty;

        public string Code { get; set; } = string.Empty;

        public int Zen { get; set; }

        public List<HnmoRewardItemConfig> Items { get; set; } = [];
    }

    private sealed class GiftCodesState
    {
        public Dictionary<string, GiftCodeDefinition> Codes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<GiftCodeClaimRecord> Claims { get; set; } = [];

        public Dictionary<string, int> TotalClaimsByCode { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> AccountClaimsByKey { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, List<OwedGiftCodeReward>> OwedByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> InProgressOwedIds { get; set; } = new(StringComparer.Ordinal);

        public Dictionary<string, List<DateTime>> WrongAttemptsByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
