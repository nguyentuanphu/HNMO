// <copyright file="CashShopCoins.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The page which shows and grants the cash shop coins of an account.
/// </summary>
public partial class CashShopCoins : ComponentBase
{
    private readonly GrantInput _input = new();
    private CashShopCoinSummary? _summary;
    private bool _isLoading = true;
    private bool _isGranting;
    private (bool Success, string Text)? _lastResult;

    /// <summary>
    /// Gets or sets the login name of the account.
    /// </summary>
    [Parameter]
    public string LoginName { get; set; } = string.Empty;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<CashShopCoins> Logger { get; set; } = null!;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationState { get; set; }

    [Inject]
    private AdminOperationExecutor Executor { get; set; } = null!;

    [Inject]
    private CashShopCoinDelivery CoinDelivery { get; set; } = null!;

    private CashShopCoinService CoinService => new(this.PersistenceContextProvider, this.GameConfigurationSource, this.Services.GetService<ISharedPersistenceContextProvider>());

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        await this.LoadAsync().ConfigureAwait(true);
        await base.OnParametersSetAsync().ConfigureAwait(true);
    }

    private static string DescribeDelivery(CashShopCoinDeliveryStatus status) => status switch
    {
        CashShopCoinDeliveryStatus.Applied => Resources.CashShopCoinsDeliveredNow,
        CashShopCoinDeliveryStatus.Pending => Resources.CashShopCoinsDeliveredPending,
        _ => Resources.CashShopCoinsDeliveredLater,
    };

    private static int GetBalance(CashShopCoinSummary summary, CashShopCoinType coinType)
    {
        return coinType switch
        {
            CashShopCoinType.WCoinC => summary.WCoinC,
            CashShopCoinType.WCoinP => summary.WCoinP,
            _ => summary.GoblinPoints,
        };
    }

    private string GetPendingText(CashShopCoinSummary summary, CashShopCoinType coinType)
    {
        var pending = summary.Grants.Where(g => g.CoinType == coinType && g.AppliedAt is null).Sum(g => (long)g.Amount);
        return pending == 0 ? string.Empty : string.Format(Resources.CashShopPendingAmount, pending.ToString("+#,0;-#,0"));
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            this._summary = await this.CoinService.GetSummaryAsync(this.LoginName).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading the cash shop coins of account {LoginName}.", this.LoginName);
            this.ToastService.ShowError(string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task OnGrantAsync()
    {
        if (!this._input.SetBalance && this._input.Amount == 0)
        {
            this.ToastService.ShowError(Resources.CashShopAmountMustNotBeZero);
            return;
        }

        if (this._input.SetBalance && this._input.Amount < 0)
        {
            this.ToastService.ShowError(Resources.CashShopBalanceMustNotBeNegative);
            return;
        }

        this._isGranting = true;
        try
        {
            var user = this.AuthenticationState is { } state ? (await state.ConfigureAwait(true)).User.Identity?.Name : null;
            var coinType = this._input.CoinType;
            var amount = this._input.Amount;
            var coinCaption = CashShopCoinCaption.Get(coinType);

            // K3: adding coins, or setting a balance (which can raise it), is for the host or a delegated admin only.
            // Setting a balance counts its full target towards a delegate's daily coin limit.
            if (this._input.SetBalance || amount > 0)
            {
                var caller = await this.Executor.RequireAsync(AdminRoles.CashShop, default).ConfigureAwait(true);
                await this.Executor.Gifts.AuthorizeAsync(caller, this._input.Reason, 0, Math.Max(0, amount)).ConfigureAwait(true);
            }

            (CashShopCoinGrantStatus? Status, int Amount) outcome;
            if (this._input.SetBalance)
            {
                // The result (with the change "amount") goes into the audit; the weekly gift summary counts only an increase.
                var changed = await this.Executor.ExecuteAsync(
                    AdminRoles.CashShop,
                    "cashshop_set_balance",
                    new { this.LoginName, coinType, balance = amount, this._input.Reason, itemCount = 0, coinCount = Math.Max(0, amount) },
                    async actor =>
                    {
                        var (status, change) = await this.CoinService.SetBalanceAsync(this.LoginName, coinType, amount, this._input.Reason, actor.Name).ConfigureAwait(false);
                        return new CashShopSetBalanceOutcome(status, change);
                    },
                    default,
                    value => value.Status is null or CashShopCoinGrantStatus.Created).ConfigureAwait(true);
                outcome = (changed.Status, changed.Amount);
            }
            else
            {
                var status = await this.Executor.ExecuteAsync(
                    AdminRoles.CashShop,
                    "cashshop_grant",
                    new { this.LoginName, coinType, amount, this._input.Reason, itemCount = 0, coinCount = Math.Max(0, amount) },
                    async actor =>
                    {
                        var result = await this.CoinService.GrantAsync(this.LoginName, coinType, amount, this._input.Reason, null, actor.Name).ConfigureAwait(false);
                        return result.Status;
                    },
                    default,
                    value => value is CashShopCoinGrantStatus.Created or CashShopCoinGrantStatus.AlreadyGranted).ConfigureAwait(true);
                outcome = (status, amount);
            }

            if (outcome.Status is null)
            {
                this._lastResult = (true, string.Format(Resources.CashShopCoinsBalanceUnchanged, amount.ToString("N0"), coinCaption, this.LoginName));
                this.ToastService.ShowInfo(this._lastResult.Value.Text);
            }
            else if (outcome.Status == CashShopCoinGrantStatus.Created)
            {
                this.Logger.LogInformation("Admin {User} granted {Amount} {CoinType} to account {LoginName}.", user, outcome.Amount, coinType, this.LoginName);
                var delivery = await this.CoinDelivery.ApplyNowAsync(this.LoginName).ConfigureAwait(true);
                var changed = this._input.SetBalance
                    ? string.Format(Resources.CashShopCoinsBalanceSet, amount.ToString("N0"), coinCaption, this.LoginName, outcome.Amount.ToString("+#,0;-#,0"))
                    : string.Format(Resources.CashShopCoinsAdded, outcome.Amount.ToString("+#,0;-#,0"), coinCaption, this.LoginName);
                this._lastResult = (true, $"{changed} {DescribeDelivery(delivery)}");
                this.ToastService.ShowSuccess(this._lastResult.Value.Text, Resources.CashShopCoinsGranted);
                this._input.Amount = 0;
                this._input.Reason = null;
            }
            else
            {
                this._lastResult = (false, Resources.CashShopCoinsAccountNotFound);
                this.ToastService.ShowError(Resources.CashShopCoinsAccountNotFound);
            }

            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error granting cash shop coins to account {LoginName}.", this.LoginName);
            this.ToastService.ShowError(string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
        }
        finally
        {
            this._isGranting = false;
        }
    }

    /// <summary>
    /// The input of a grant.
    /// </summary>
    private sealed class GrantInput
    {
        /// <summary>
        /// Gets or sets the coin type.
        /// </summary>
        public CashShopCoinType CoinType { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the <see cref="Amount"/> is the new balance, instead of an amount to add.
        /// </summary>
        public bool SetBalance { get; set; }

        /// <summary>
        /// Gets or sets the amount to add, or the new balance.
        /// </summary>
        public int Amount { get; set; }

        /// <summary>
        /// Gets or sets the reason.
        /// </summary>
        [MaxLength(API.CashShopCoinGrantRequest.ReasonMaximumLength)]
        public string? Reason { get; set; }
    }
}
