// <copyright file="CashShopOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited Cash Shop coin balance and grant operations (§2.4.2, §3).</summary>
public sealed class CashShopOperations(
    AdminOperationExecutor executor,
    CashShopOperations.ICashShopStore? store = null)
{
    /// <summary>Abstraction for querying and granting Cash Shop coins.</summary>
    public interface ICashShopStore
    {
        /// <summary>Gets coin balances for <paramref name="loginName"/>.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The balance breakdown, or <c>null</c> if account not found.</returns>
        Task<(int WCoinC, int WCoinP, int GoblinPoints)?> GetBalanceAsync(string loginName, CancellationToken cancellationToken);

        /// <summary>Grants <paramref name="amount"/> of <paramref name="coinType"/> to <paramref name="loginName"/>.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="coinType">The coin type.</param>
        /// <param name="amount">The amount to grant.</param>
        /// <param name="reason">Optional reason.</param>
        /// <param name="reference">Optional idempotency reference.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if granted; <c>false</c> if account not found.</returns>
        Task<bool> GrantAsync(string loginName, CashShopCoinType coinType, int amount, string? reason, string? reference, CancellationToken cancellationToken);
    }

    /// <summary>Gets Cash Shop coin balances (<c>CashShop</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The balance payload.</returns>
    public async ValueTask<object> GetBalanceAsync(string loginName, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(AdminRoles.CashShop, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(loginName))
        {
            throw new AdminOperationException("Login name is required.", AdminOperationErrorKind.InvalidInput);
        }

        if (store is null)
        {
            throw new AdminOperationException("Cash Shop store is unavailable.", AdminOperationErrorKind.Unavailable);
        }

        var balance = await store.GetBalanceAsync(loginName, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminResourceNotFoundException($"Account '{loginName}' was not found.", nameof(loginName));
        return new { loginName, wCoinC = balance.WCoinC, wCoinP = balance.WCoinP, goblinPoints = balance.GoblinPoints };
    }

    /// <summary>Grants Cash Shop coins (<c>CashShop</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="coinType">The coin type.</param>
    /// <param name="amount">The positive amount.</param>
    /// <param name="reason">Optional reason (max 200 chars).</param>
    /// <param name="reference">Optional reference (max 100 chars).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The grant outcome.</returns>
    public ValueTask<object> GrantAsync(
        string loginName,
        CashShopCoinType coinType,
        int amount,
        string? reason = null,
        string? reference = null,
        CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            AdminRoles.CashShop,
            "cashshop_grant",
            new { loginName, coinType = coinType.ToString(), amount, reason, reference },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(loginName))
                {
                    throw new AdminOperationException("Login name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (!Enum.IsDefined(coinType))
                {
                    throw new AdminOperationException($"Unknown coin type '{coinType}'.", AdminOperationErrorKind.InvalidInput);
                }

                if (amount <= 0)
                {
                    throw new AdminOperationException("Coin amount must be positive.", AdminOperationErrorKind.InvalidInput);
                }

                if (reason is { Length: > 200 })
                {
                    throw new AdminOperationException("Reason must be at most 200 characters.", AdminOperationErrorKind.InvalidInput);
                }

                if (reference is { Length: > 100 })
                {
                    throw new AdminOperationException("Reference must be at most 100 characters.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Cash Shop store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await store.GrantAsync(loginName, coinType, amount, reason, reference, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Account '{loginName}' was not found.", nameof(loginName));
                }

                return new { loginName, coinType = coinType.ToString(), amount, granted = true };
            },
            cancellationToken);
}
