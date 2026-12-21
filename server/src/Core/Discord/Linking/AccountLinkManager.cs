// <copyright file="AccountLinkManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Result of redeeming a one-time link code on Discord.
/// </summary>
/// <param name="AccountId">Linked account identifier.</param>
/// <param name="CharacterName">Selected character name, if any.</param>
/// <param name="ReplacedExternalUserId">Previous Discord user ID replaced on this account, if different.</param>
public sealed record AccountLinkOutcome(Guid AccountId, string? CharacterName, string? ReplacedExternalUserId);

/// <summary>
/// Outcome of selecting the active character on a linked account.
/// </summary>
public enum LinkCharacterSelectionOutcome
{
    /// <summary>The character was updated.</summary>
    Selected = 0,

    /// <summary>The Discord user is not linked.</summary>
    NotLinked = 1,

    /// <summary>The character does not belong to the linked account.</summary>
    CharacterNotFound = 2,
}

/// <summary>
/// Manages Discord account link codes, SHA-256 hashing, 10-minute expiry (OQ-12),
/// and shared 30-second cooldown across packet C1 F5:04 and chat /discord link (OQ-10).
/// </summary>
public sealed class AccountLinkManager
{
    /// <summary>Unambiguous 32-character code alphabet (excludes 0, O, 1, I).</summary>
    public const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>Raw character count of a one-time code before hyphen formatting.</summary>
    public const int CodeLength = 8;

    /// <summary>Code validity window (10 minutes; exact boundary accepted per OQ-12).</summary>
    public static readonly TimeSpan CodeValidity = TimeSpan.FromMinutes(10);

    /// <summary>Minimum delay between link-code requests per player/account (OQ-10).</summary>
    public static readonly TimeSpan LinkCodeCooldown = TimeSpan.FromSeconds(30);

    private readonly Func<IPlayerContext> _createContext;
    private readonly TimeProvider _timeProvider;
    private readonly ConditionalWeakTable<object, CooldownBox> _playerCooldowns = new();
    private readonly object _accountCooldownLock = new();
    private readonly Dictionary<Guid, DateTimeOffset> _accountCooldowns = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountLinkManager"/> class.
    /// </summary>
    /// <param name="createContext">Factory creating short-lived persistence contexts.</param>
    /// <param name="timeProvider">Optional time provider for deterministic testing.</param>
    public AccountLinkManager(Func<IPlayerContext> createContext, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(createContext);
        this._createContext = createContext;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Normalizes a user-entered code (keeps letters/digits only, invariant uppercase).
    /// </summary>
    /// <param name="code">Raw input code.</param>
    /// <returns>Normalized code string.</returns>
    public static string NormalizeCode(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var builder = new StringBuilder(code.Length);
        foreach (var ch in code)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToUpperInvariant(ch));
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Computes the uppercase hexadecimal SHA-256 hash of a normalized code.
    /// </summary>
    /// <param name="normalizedCode">Normalized uppercase code.</param>
    /// <returns>Uppercase hex SHA-256 digest.</returns>
    public static string HashNormalizedCode(string normalizedCode) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedCode)));

    /// <summary>
    /// Parses a notification keyword (<c>login</c>, <c>letter</c>, <c>friend</c>).
    /// </summary>
    /// <param name="keyword">Input keyword.</param>
    /// <returns>The matching flag, or <see cref="AccountNotificationTypes.None"/>.</returns>
    public static AccountNotificationTypes ParseNotificationKeyword(string? keyword) => keyword?.ToLowerInvariant() switch
    {
        "login" => AccountNotificationTypes.LoginAttempt,
        "letter" => AccountNotificationTypes.LetterReceived,
        "friend" => AccountNotificationTypes.FriendOnline,
        _ => AccountNotificationTypes.None,
    };

    /// <summary>
    /// Attempts to generate a one-time link code while enforcing the shared 30-second cooldown
    /// for both packet <c>C1 F5:04</c> and chat command <c>/discord link</c> (OQ-10).
    /// </summary>
    /// <param name="accountId">Account identifier.</param>
    /// <param name="characterName">Initial selected character name.</param>
    /// <param name="playerKey">Optional player object instance for weak-reference cooldown tracking.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tuple of result and generated <c>XXXX-XXXX</c> code when created.</returns>
    public async ValueTask<(DiscordLinkCodeResult Result, string? Code)> TryCreateCodeWithCooldownAsync(
        Guid accountId,
        string? characterName,
        object? playerKey = null,
        CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow();
        if (!this.TryReserveCooldown(accountId, playerKey, now))
        {
            return (DiscordLinkCodeResult.TooSoon, null);
        }

        var code = await this.CreateCodeCoreAsync(accountId, DiscordRealmProfile.AccountLinkProvider, characterName, now.UtcDateTime, cancellationToken).ConfigureAwait(false);
        return (DiscordLinkCodeResult.Created, code);
    }

    /// <summary>
    /// Redeems a one-time code for a Discord user, clearing <c>CodeHash</c> and <c>CodeExpiresAt</c>.
    /// </summary>
    /// <param name="code">User-supplied code (case- and dash-insensitive).</param>
    /// <param name="externalUserId">Discord user ID.</param>
    /// <param name="externalUserName">Discord username.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The link outcome, or <see langword="null"/> if invalid or expired.</returns>
    public async ValueTask<AccountLinkOutcome?> LinkAsync(
        string code,
        string externalUserId,
        string externalUserName,
        CancellationToken cancellationToken = default)
    {
        var codeHash = HashNormalizedCode(NormalizeCode(code));
        using var context = this._createContext();
        var linked = await context.TryLinkAccountAsync(
            DiscordRealmProfile.AccountLinkProvider,
            codeHash,
            this._timeProvider.GetUtcNow().UtcDateTime,
            externalUserId,
            externalUserName,
            cancellationToken).ConfigureAwait(false);

        return linked is { } value
            ? new AccountLinkOutcome(value.AccountId, value.CharacterName, value.PreviousUserId)
            : null;
    }

    /// <summary>Gets the confirmed link of an account, or <see langword="null"/>.</summary>
    /// <param name="accountId">Account identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The confirmed link or <see langword="null"/>.</returns>
    public async ValueTask<AccountExternalLink?> GetLinkAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        using var context = this._createContext();
        var link = await context.GetAccountExternalLinkAsync(accountId, DiscordRealmProfile.AccountLinkProvider, cancellationToken).ConfigureAwait(false);
        return link?.ExternalUserId is null ? null : link;
    }

    /// <summary>Gets the link associated with a Discord user ID.</summary>
    /// <param name="externalUserId">Discord user ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The link or <see langword="null"/>.</returns>
    public async ValueTask<AccountExternalLink?> GetLinkByUserAsync(string externalUserId, CancellationToken cancellationToken = default)
    {
        using var context = this._createContext();
        return await context.GetAccountExternalLinkByUserAsync(DiscordRealmProfile.AccountLinkProvider, externalUserId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Unlinks an account and publishes <see cref="AccountUnlinkedEvent"/> when confirmed.</summary>
    /// <param name="accountId">Account identifier.</param>
    /// <param name="eventPublisher">Optional event publisher.</param>
    /// <param name="serverId">Originating server ID (0 for admin panel).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The unlinked Discord user ID, or <see langword="null"/> if not linked.</returns>
    public async ValueTask<string?> UnlinkAccountAsync(
        Guid accountId,
        IEventPublisher? eventPublisher = null,
        byte serverId = 0,
        CancellationToken cancellationToken = default)
    {
        string? externalUserId;
        using (var context = this._createContext())
        {
            if (await context.GetAccountExternalLinkAsync(accountId, DiscordRealmProfile.AccountLinkProvider, cancellationToken).ConfigureAwait(false) is not { } link)
            {
                return null;
            }

            await context.DeleteAsync(link).ConfigureAwait(false);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            externalUserId = link.ExternalUserId;
        }

        if (externalUserId is not null && eventPublisher is not null)
        {
            await eventPublisher.GameEventAsync(
                new AccountUnlinkedEvent(serverId, this._timeProvider.GetUtcNow().UtcDateTime, DiscordRealmProfile.AccountLinkProvider, externalUserId)).ConfigureAwait(false);
        }

        return externalUserId;
    }

    /// <summary>Unlinks a Discord user.</summary>
    /// <param name="externalUserId">Discord user ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if removed; otherwise <see langword="false"/>.</returns>
    public async ValueTask<bool> UnlinkUserAsync(string externalUserId, CancellationToken cancellationToken = default)
    {
        using var context = this._createContext();
        if (await context.GetAccountExternalLinkByUserAsync(DiscordRealmProfile.AccountLinkProvider, externalUserId, cancellationToken).ConfigureAwait(false) is not { } link)
        {
            return false;
        }

        await context.DeleteAsync(link).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Selects the display character of a linked Discord user after verifying account ownership.</summary>
    /// <param name="externalUserId">Discord user ID.</param>
    /// <param name="characterName">Target character name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The selection result.</returns>
    public async ValueTask<LinkCharacterSelectionOutcome> SelectCharacterAsync(
        string externalUserId,
        string characterName,
        CancellationToken cancellationToken = default)
    {
        using var context = this._createContext();
        if (await context.GetAccountExternalLinkByUserAsync(DiscordRealmProfile.AccountLinkProvider, externalUserId, cancellationToken).ConfigureAwait(false) is not { } link)
        {
            return LinkCharacterSelectionOutcome.NotLinked;
        }

        if (await context.GetAccountIdByCharacterNameAsync(characterName, cancellationToken).ConfigureAwait(false) != link.AccountId)
        {
            return LinkCharacterSelectionOutcome.CharacterNotFound;
        }

        link.CharacterName = characterName;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return LinkCharacterSelectionOutcome.Selected;
    }

    /// <summary>Updates or toggles a DM notification flag by account ID.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="type">Notification flag.</param>
    /// <param name="enabled">Explicit state, or <see langword="null"/> to toggle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated flags, or <see langword="null"/> if not linked.</returns>
    public ValueTask<AccountNotificationTypes?> SetNotificationAsync(
        Guid accountId,
        AccountNotificationTypes type,
        bool? enabled,
        CancellationToken cancellationToken = default) =>
        this.SetNotificationCoreAsync(ctx => ctx.GetAccountExternalLinkAsync(accountId, DiscordRealmProfile.AccountLinkProvider, cancellationToken), type, enabled, cancellationToken);

    /// <summary>Updates or toggles a DM notification flag by Discord user ID.</summary>
    /// <param name="externalUserId">Discord user ID.</param>
    /// <param name="type">Notification flag.</param>
    /// <param name="enabled">Explicit state, or <see langword="null"/> to toggle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated flags, or <see langword="null"/> if not linked.</returns>
    public ValueTask<AccountNotificationTypes?> SetNotificationByUserAsync(
        string externalUserId,
        AccountNotificationTypes type,
        bool? enabled,
        CancellationToken cancellationToken = default) =>
        this.SetNotificationCoreAsync(ctx => ctx.GetAccountExternalLinkByUserAsync(DiscordRealmProfile.AccountLinkProvider, externalUserId, cancellationToken), type, enabled, cancellationToken);

    private bool TryReserveCooldown(Guid accountId, object? playerKey, DateTimeOffset now)
    {
        if (playerKey is not null)
        {
            var box = this._playerCooldowns.GetValue(playerKey, static _ => new CooldownBox());
            lock (box)
            {
                if (box.LastIssuedUtc is { } last && now - last < LinkCodeCooldown)
                {
                    return false;
                }

                if (!this.CheckAndSetAccountCooldown(accountId, now))
                {
                    return false;
                }

                box.LastIssuedUtc = now;
                return true;
            }
        }

        return this.CheckAndSetAccountCooldown(accountId, now);
    }

    private bool CheckAndSetAccountCooldown(Guid accountId, DateTimeOffset now)
    {
        lock (this._accountCooldownLock)
        {
            if (this._accountCooldowns.TryGetValue(accountId, out var last) && now - last < LinkCodeCooldown)
            {
                return false;
            }

            if (this._accountCooldowns.Count > 512)
            {
                var expired = this._accountCooldowns
                    .Where(pair => now - pair.Value >= LinkCodeCooldown)
                    .Select(pair => pair.Key)
                    .ToList();
                foreach (var key in expired)
                {
                    this._accountCooldowns.Remove(key);
                }
            }

            this._accountCooldowns[accountId] = now;
            return true;
        }
    }

    private async ValueTask<string> CreateCodeCoreAsync(
        Guid accountId,
        string provider,
        string? characterName,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var raw = string.Create(CodeLength, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
            }
        });

        using var context = this._createContext();
        var link = await context.GetAccountExternalLinkAsync(accountId, provider, cancellationToken).ConfigureAwait(false);
        if (link is null)
        {
            link = context.CreateNew<AccountExternalLink>();
            link.AccountId = accountId;
            link.Provider = provider;
        }

        link.CodeHash = HashNormalizedCode(raw);
        link.CodeExpiresAt = nowUtc.Add(CodeValidity);
        link.CharacterName = characterName;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return $"{raw[..(CodeLength / 2)]}-{raw[(CodeLength / 2)..]}";
    }

    private async ValueTask<AccountNotificationTypes?> SetNotificationCoreAsync(
        Func<IPlayerContext, ValueTask<AccountExternalLink?>> loadLink,
        AccountNotificationTypes type,
        bool? enabled,
        CancellationToken cancellationToken)
    {
        using var context = this._createContext();
        if (await loadLink(context).ConfigureAwait(false) is not { ExternalUserId: not null } link)
        {
            return null;
        }

        if (type != AccountNotificationTypes.None)
        {
            var next = enabled ?? !link.Notifications.HasFlag(type);
            link.Notifications = next ? link.Notifications | type : link.Notifications & ~type;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return link.Notifications;
    }

    private sealed class CooldownBox
    {
        public DateTimeOffset? LastIssuedUtc { get; set; }
    }
}
