// <copyright file="WelcomeCoins.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// The welcome coins of a new player account (i393). The server gives them itself, in the save which makes the account:
/// the amount and coin type come from the host's settings, never from the caller, so the website's key needs no right
/// to give coins. The reference <c>welcome-{login}</c> is unique, so an account never gets them twice. A renamed account
/// keeps its reference; a new account which takes the free name gets one of its own.
/// </summary>
public static class WelcomeCoins
{
    /// <summary>The highest amount a host can set.</summary>
    public const int MaximumAmount = 1_000_000;

    /// <summary>Who gave the coins, as the coin history shows it.</summary>
    public const string GrantedBy = "HNMO welcome coins";

    /// <summary>The reason, as the coin history shows it (the website's text from before).</summary>
    public const string Reason = "Welcome coins";

    internal const string ReferencePrefix = "welcome-";

    /// <summary>How long after signing up a missed gift can still be asked for by signing up again.</summary>
    internal static readonly TimeSpan SecondTryPeriod = TimeSpan.FromHours(24);

    /// <summary>What a new account gets.</summary>
    /// <param name="Amount">The amount; 0 gives nothing.</param>
    /// <param name="CoinType">The coin type.</param>
    public sealed record Offer(int Amount, CashShopCoinType CoinType)
    {
        /// <inheritdoc />
        public override string ToString() => this.Amount > 0 ? $"{this.Amount} {this.CoinType}" : string.Empty;
    }

    /// <summary>Reads what a new account gets from the host's settings.</summary>
    /// <returns>
    /// The offer; <c>null</c> when the settings can't be read, or don't hold the amount yet which the host had set for the
    /// website, so nobody gets a wrong amount.
    /// </returns>
    public static Offer? ReadOffer()
    {
        try
        {
            var settings = AdminGiftAuthorityService.LoadHostSettings();
            if (Environment.GetEnvironmentVariable(HostSettingsStore.WelcomeCoinsWaitVariableName) == "1"
                && !HostSettingsStore.HoldsWelcomeCoins(AdminGiftAuthorityService.HostSettingsPathOverride ?? HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)))
            {
                return null;
            }

            return Enum.TryParse<CashShopCoinType>(settings.WelcomeCoinType, true, out var coinType) && Enum.IsDefined(coinType)
                ? new Offer(CashShopFeaturePlugIn.GivesNewCoins ? Math.Clamp(settings.WelcomeCoins, 0, MaximumAmount) : 0, coinType)
                : null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The unique reference of an account's welcome coins, the same as the website used before.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The reference.</returns>
    public static string Reference(string loginName) => ReferencePrefix + loginName.ToLowerInvariant();

    /// <summary>Adds the coins of a new account to its context; the caller saves both together.</summary>
    /// <param name="context">The context which made the account.</param>
    /// <param name="account">The new account, with its login name and state.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What the account gets with the save.</returns>
    public static async ValueTask<WelcomeCoinResult> AddToNewAccountAsync(IPlayerContext context, Account account, CancellationToken cancellationToken = default)
    {
        if (account.State != AccountState.Normal)
        {
            return new WelcomeCoinResult(string.Empty, false);
        }

        if (ReadOffer() is not { } offer)
        {
            return new WelcomeCoinResult(string.Empty, true);
        }

        if (offer.Amount == 0)
        {
            return new WelcomeCoinResult(string.Empty, false);
        }

        return await AddAsync(context, account, offer, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gives the coins an account missed when it was made. Only a player's account of the last day gets them; asking
    /// again changes nothing. The caller has checked the player's password.
    /// </summary>
    /// <param name="context">The context which holds the account.</param>
    /// <param name="account">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What the account has got.</returns>
    public static async ValueTask<WelcomeCoinResult> GiveMissedAsync(IPlayerContext context, Account account, CancellationToken cancellationToken)
    {
        if (await FindGivenAsync(context, account, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        if (account.IsBot || account.IsTemplate || account.State != AccountState.Normal
            || TestAccountRegistry.IsTestAccount(account.LoginName)
            || DateTime.UtcNow - account.RegistrationDate.ToUniversalTime() > SecondTryPeriod)
        {
            return new WelcomeCoinResult(string.Empty, false);
        }

        if (ReadOffer() is not { } offer)
        {
            return new WelcomeCoinResult(string.Empty, true);
        }

        if (offer.Amount == 0)
        {
            return new WelcomeCoinResult(string.Empty, false);
        }

        var welcome = await AddAsync(context, account, offer, cancellationToken).ConfigureAwait(false);
        try
        {
            return await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false) ? welcome : new WelcomeCoinResult(string.Empty, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Another try at the same time may have given them: the unique reference then refuses this one.
            return await FindGivenAsync(context, account, cancellationToken).ConfigureAwait(false) ?? new WelcomeCoinResult(string.Empty, true);
        }
    }

    /// <summary>What the account got as welcome coins, also under a name it had before; <c>null</c> when it got none.</summary>
    private static async ValueTask<WelcomeCoinResult?> FindGivenAsync(IPlayerContext context, Account account, CancellationToken cancellationToken)
    {
        var grants = await context.GetLatestCashShopCoinGrantsAsync(account.GetId(), int.MaxValue, cancellationToken).ConfigureAwait(false);
        return grants.FirstOrDefault(grant => grant.Reference?.StartsWith(ReferencePrefix, StringComparison.Ordinal) is true) is { } given
            ? new WelcomeCoinResult(new Offer(given.Amount, given.CoinType).ToString(), false)
            : null;
    }

    /// <summary>Adds the coins to the context. When another try has given them since the last look, nothing is added.</summary>
    private static async ValueTask<WelcomeCoinResult> AddAsync(IPlayerContext context, Account account, Offer offer, CancellationToken cancellationToken)
    {
        var reference = Reference(account.LoginName);
        if (await context.GetCashShopCoinGrantByReferenceAsync(reference, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            if (existing.AccountId == account.GetId())
            {
                return new WelcomeCoinResult(new Offer(existing.Amount, existing.CoinType).ToString(), false);
            }

            // An account which had this name before keeps the reference.
            reference = $"{reference}-{account.GetId():N}";
        }

        var grant = context.CreateNew<CashShopCoinGrant>();
        grant.AccountId = account.GetId();
        grant.CoinType = offer.CoinType;
        grant.Amount = offer.Amount;
        grant.Reason = Reason;
        grant.Reference = reference;
        grant.GrantedBy = GrantedBy;
        grant.CreatedAt = DateTime.UtcNow;
        return new WelcomeCoinResult(offer.ToString(), false);
    }
}
