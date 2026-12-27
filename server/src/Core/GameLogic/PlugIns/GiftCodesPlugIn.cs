// <copyright file="GiftCodesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Manages promotional gift codes, rate limiting, claim logs, and in-game/website redemptions.</summary>
[Guid("6b2e9f41-3c7d-4a85-b1e0-92d4f57a6c13")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GiftCodesPlugIn_Name), Description = nameof(PlugInResources.GiftCodesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GiftCodesPlugIn : IFeaturePlugIn, IPlayerStateChangedPlugIn, ISupportCustomConfiguration<GiftCodesConfiguration>, ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "giftCodes";

    /// <inheritdoc />
    public GiftCodesConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the persistent state store.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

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
        if (string.Equals(source, "website", StringComparison.OrdinalIgnoreCase) && !settings.AllowWebsite)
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

        var claims = state.Claims.Where(c => string.Equals(c.Code, codeKey, StringComparison.OrdinalIgnoreCase)).ToList();
        if (entry.MaxTotalClaims > 0 && claims.Count >= entry.MaxTotalClaims)
        {
            var depleted = player.GetText($"Gift code '{codeKey}' has reached its maximum redemptions.", $"Gift code '{codeKey}' đã hết lượt nhận.");
            await this.SendStateAsync(player, requested: true, success: false, depleted).ConfigureAwait(false);
            return (false, depleted);
        }

        var accountClaims = claims.Count(c => string.Equals(c.AccountName, account.LoginName, StringComparison.OrdinalIgnoreCase));
        var perAccountCap = entry.MaxClaimsPerAccount > 0 ? entry.MaxClaimsPerAccount : 1;
        if (accountClaims >= perAccountCap)
        {
            var already = player.GetText($"You have already redeemed gift code '{codeKey}'.", $"Tài khoản của bạn đã nhận gift code '{codeKey}' rồi.");
            await this.SendStateAsync(player, requested: true, success: false, already).ConfigureAwait(false);
            return (false, already);
        }

        if (!await HnmoRewardHelper.TryGrantRewardsAsync(
                player,
                entry.Zen,
                entry.Coins,
                entry.CoinType,
                entry.Items,
                coinReference: $"giftcode:{codeKey}:{account.LoginName}:{accountClaims + 1}",
                coinReason: $"Gift code {codeKey}").ConfigureAwait(false))
        {
            var bagFull = player.GetText("Make space in your inventory before redeeming this gift code.", "Hãy dọn trống hành trang trước khi nhận gift code này.");
            await this.SendStateAsync(player, requested: true, success: false, bagFull).ConfigureAwait(false);
            return (false, bagFull);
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
                next.Claims.RemoveRange(0, next.Claims.Count - keep);
            }

            return next;
        });

        var ok = player.GetText($"Redeemed gift code '{codeKey}'!", $"Đã nhận thành công gift code '{codeKey}'!");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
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

        var json = JsonSerializer.Serialize(new
        {
            v = 1,
            on = true,
            website = settings.AllowWebsite,
            owed = Array.Empty<object>(),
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

    private static string NormalizeCode(string? raw) => (raw ?? string.Empty).Trim().ToUpperInvariant();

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

    private sealed class GiftCodesState
    {
        public Dictionary<string, GiftCodeDefinition> Codes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<GiftCodeClaimRecord> Claims { get; set; } = [];

        public Dictionary<string, List<DateTime>> WrongAttemptsByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
