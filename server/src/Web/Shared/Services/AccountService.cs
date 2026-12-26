// <copyright file="AccountService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Properties;

/// <summary>
/// Service for <see cref="Account"/>s.
/// </summary>
public class AccountService : IDataService<Account>, ISupportDataChangedNotification, IDisposable
{
    private readonly AdminOperationExecutor _executor;
    private readonly IToastService _toastService;

    private readonly IDataSource<Account> _dataSource;
    private readonly IModalService _modalService;
    private readonly Debouncer _debouncer = new(300);

    private string _searchFilter = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountService"/> class.
    /// </summary>
    /// <param name="dataSource">The player context.</param>
    /// <param name="modalService">The modal service.</param>
    /// <param name="executor">The shared audit executor.</param>
    /// <param name="toastService">The error notifier.</param>
    public AccountService(IDataSource<Account> dataSource, IModalService modalService, AdminOperationExecutor executor, IToastService toastService)
    {
        this._dataSource = dataSource;
        this._executor = executor;
        this._toastService = toastService;
        this._modalService = modalService;
    }

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <summary>
    /// Gets or sets the search filter query.
    /// </summary>
    public string SearchFilter
    {
        get => this._searchFilter;
        set
        {
            var newValue = value ?? string.Empty;
            if (this._searchFilter != newValue)
            {
                this._searchFilter = newValue;
                if (string.IsNullOrEmpty(newValue))
                {
                    this._debouncer.Cancel();
                    this.DataChanged?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    _ = this._debouncer.DebounceAsync(this.RaiseDataChangedAsync);
                }
            }
        }
    }

    /// <summary>
    /// Returns a slice of the account list, defined by an offset and a count.
    /// </summary>
    /// <param name="offset">The offset.</param>
    /// <param name="count">The count.</param>
    /// <returns>A slice of the account list, defined by an offset and a count.</returns>
    public async Task<List<Account>> GetAsync(int offset, int count)
    {
        try
        {
            if (this.SeparateSource is { } separateSource)
            {
                return await this.GetSharedAsync(separateSource, offset, count).ConfigureAwait(false);
            }

            var playerContext = (IPlayerContext)await this._dataSource.GetContextAsync().ConfigureAwait(false);
            var filter = this.SearchFilter.Trim();
            if (string.IsNullOrWhiteSpace(filter))
            {
                return (await playerContext.GetAccountsOrderedByLoginNameAsync(offset, count).ConfigureAwait(false)).ToList();
            }

            var results = (await playerContext.SearchAccountsAsync(filter, offset, count).ConfigureAwait(false)).ToList();
            if (results.Count == 0 && offset > 0)
            {
                // The filter narrowed the result set down to less entries than the current page offset - show the first page instead.
                results = (await playerContext.SearchAccountsAsync(filter, 0, count).ConfigureAwait(false)).ToList();
            }

            return results;
        }
        catch
        {
            return new List<Account>();
        }
    }

    /// <summary>
    /// Creates a new Account in a modal dialog.
    /// </summary>
    public async Task CreateNewInModalDialogAsync()
    {
        GameConfiguration? gameConfiguration = null;
        if (this._dataSource is AccountDataSource accountDataSource)
        {
            gameConfiguration = await accountDataSource.GameConfigurationSource.GetOwnerUnlessSharedHostAsync().ConfigureAwait(true);
        }

        var accountParameters = new AccountCreationParameters
        {
            ValidateLoginName = (loginName, allowReserved) =>
            {
                var match = BannedWordsPlugIn.EvaluateForAdminOrRegistration(loginName, gameConfiguration, allowReservedName: allowReserved);
                return match.IsMatched
                    ? string.Format(Resources.NameRestrictedByRule, match.MatchedTerm, match.MatchMode)
                    : null;
            },
        };
        var parameters = new ModalParameters();
        parameters.Add(nameof(ModalCreateNew<AccountCreationParameters>.Item), accountParameters);
        var options = new ModalOptions
        {
            DisableBackgroundCancel = true,
        };

        var modal = this._modalService.Show<ModalCreateNew<AccountCreationParameters>>(string.Format(HNMO.Web.Shared.Properties.Resources.CreateType, HNMO.DataModel.ModelResourceProvider.GetTypeCaption<Account>()), parameters, options);
        var result = await modal.Result.ConfigureAwait(false);
        if (!result.Cancelled)
        {
            try
            {
                await this._executor.ExecuteAsync(
                    AdminRoles.Operator,
                    "accounts_create",
                    new { accountParameters.LoginName, accountParameters.EMail, accountParameters.State },
                    async _ =>
                    {
                        if (accountParameters.State is not (AccountState.Normal or AccountState.Banned or AccountState.TemporarilyBanned))
                        {
                            await this._executor.RequireAsync(AdminRoles.Administrator, default).ConfigureAwait(false);
                        }

                        var match = BannedWordsPlugIn.EvaluateForAdminOrRegistration(accountParameters.LoginName, gameConfiguration, allowReservedName: accountParameters.AllowReservedName);
                        if (match.IsMatched)
                        {
                            throw new AdminOperationException(string.Format(Resources.NameRestrictedByRule, match.MatchedTerm, match.MatchMode), AdminOperationErrorKind.InvalidInput);
                        }

                        if (AccountDeletionStore.IsPurgedTombstone(accountParameters.LoginName))
                        {
                            // Nobody gets what is still kept under the name of an account which was deleted for good.
                            throw new AdminOperationException(string.Format(Resources.NameOfDeletedAccount, accountParameters.LoginName), AdminOperationErrorKind.Conflict);
                        }

                        // A new account belongs to all seasons, so it is made in the shared database.
                        using var sharedContext = this.SeparateSource is { } separateSource
                            ? await separateSource.CreateSharedContextAsync().ConfigureAwait(false)
                            : null;
                        var context = sharedContext ?? await this._dataSource.GetContextAsync().ConfigureAwait(false);
                        if (AccountDeletionStore.IsPurgedTombstone(accountParameters.LoginName)
                            || (context is IPlayerContext playerContext
                                && await playerContext.GetAccountByLoginNameAsync(accountParameters.LoginName).ConfigureAwait(false) is not null))
                        {
                            var isVi = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
                            throw new AdminOperationException(
                                isVi
                                    ? $"Tài khoản '{accountParameters.LoginName}' đã tồn tại."
                                    : $"Account '{accountParameters.LoginName}' already exists.",
                                AdminOperationErrorKind.Conflict);
                        }

                        await context.SaveChangesAsync().ConfigureAwait(false);
                        var item = context.CreateNew<Account>();
                        item.LoginName = accountParameters.LoginName;
                        item.PasswordHash = BCrypt.Net.BCrypt.HashPassword(accountParameters.Password);
                        item.EMail = accountParameters.EMail;
                        item.State = accountParameters.State;
                        item.SecurityCode = accountParameters.SecurityCode;
                        item.RegistrationDate = DateTime.UtcNow;
                        var welcome = context is IPlayerContext newAccountContext
                            ? await HNMO.Web.AdminPanel.Services.WelcomeCoins.AddToNewAccountAsync(newAccountContext, item).ConfigureAwait(false)
                            : null;
                        await context.SaveChangesAsync().ConfigureAwait(false);
                        if (welcome is { CoinsFailed: true })
                        {
                            this._toastService.ShowWarning(string.Format(Resources.AccountCreatedWithoutWelcomeCoins, item.LoginName));
                        }

                        this.DataChanged?.Invoke(this, EventArgs.Empty);
                        return true;
                    },
                    default).ConfigureAwait(false);
            }
            catch (AdminOperationException ex)
            {
                this._toastService.ShowError(ex.Message);
            }
        }
    }

    /// <summary>
    /// Gets the address of the page which edits an account of the list. The list holds the shared accounts, whose ids
    /// aren't those of another season's own database: there the account is looked up by its login name.
    /// </summary>
    /// <param name="account">An account of the list.</param>
    /// <returns>The address.</returns>
    public string GetEditRoute(Account account) => this.SeparateSource is null
        ? AdminRoutes.EditAccount(account.GetId())
        : AdminRoutes.EditSeasonAccount(account.LoginName);

    /// <inheritdoc />
    public void Dispose()
    {
        this._debouncer.Dispose();
    }

    /// <summary>Gets the data source, when the shared accounts are in another database than this season's characters.</summary>
    private AccountDataSource? SeparateSource => this._dataSource is AccountDataSource { HasSeparateSharedAccounts: true } source ? source : null;

    /// <summary>
    /// Gets a page of the shared accounts. A search also finds the characters of this season, whose names only its own
    /// database knows.
    /// </summary>
    private async Task<List<Account>> GetSharedAsync(AccountDataSource source, int offset, int count)
    {
        using var shared = await source.CreateSharedContextAsync().ConfigureAwait(false);
        var filter = this.SearchFilter.Trim();
        if (string.IsNullOrWhiteSpace(filter))
        {
            return (await shared.GetAccountsOrderedByLoginNameAsync(offset, count).ConfigureAwait(false)).ToList();
        }

        // Both lists are read from their start: only then the page is the same one in the joined list.
        using var season = await source.CreateSeasonContextAsync().ConfigureAwait(false);
        var found = (await shared.SearchAccountsAsync(filter, 0, offset + count).ConfigureAwait(false)).ToList();
        var known = found.Select(a => a.LoginName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var own in await season.SearchAccountsAsync(filter, 0, offset + count).ConfigureAwait(false))
        {
            if (known.Add(own.LoginName))
            {
                // The state and the e-mail come from the shared account; bots only exist in the season.
                found.Add((await shared.SearchAccountsAsync(own.LoginName, 0, count).ConfigureAwait(false))
                    .FirstOrDefault(a => string.Equals(a.LoginName, own.LoginName, StringComparison.OrdinalIgnoreCase))
                    ?? await shared.GetAccountByLoginNameAsync(own.LoginName).ConfigureAwait(false)
                    ?? own);
            }
        }

        var ordered = found.OrderBy(a => a.LoginName, StringComparer.OrdinalIgnoreCase).ToList();
        var page = ordered.Skip(offset).Take(count).ToList();
        return page.Count == 0 && offset > 0 ? ordered.Take(count).ToList() : page;
    }

    private Task RaiseDataChangedAsync()
    {
        this.DataChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Parameters for the account creation which is used for the user interface.
    /// </summary>
    [SuppressMessage("ReSharper", "UnusedAutoPropertyAccessor.Local", Justification = "Used by data binding.")]
    private class AccountCreationParameters : IValidatableObject
    {
        [Display(ResourceType = typeof(Resources), Name = nameof(Resources.AccountCreationParameters_LoginName_Name))]
        [MaxLength(10)]
        [MinLength(3)]
        [RegularExpression(@"^[A-Za-z0-9]{3,10}$", ErrorMessageResourceType = typeof(Resources), ErrorMessageResourceName = nameof(Resources.AccountCreationParameters_LoginName_Invalid))]
        [Required]
        public string LoginName { get; set; } = string.Empty;

        [Display(ResourceType = typeof(Resources), Name = nameof(Resources.AccountCreationParameters_Password_Name))]
        [MaxLength(20)]
        [MinLength(3)]
        [RegularExpression(@"^[\x20-\x7E]{3,20}$", ErrorMessageResourceType = typeof(Resources), ErrorMessageResourceName = nameof(Resources.AccountCreationParameters_Password_Invalid))]
        [Required]
        [Secret]
        public string Password { get; set; } = string.Empty;

        [Display(ResourceType = typeof(Resources), Name = nameof(Resources.AccountCreationParameters_SecurityCode_Name))]
        [MaxLength(10)]
        [MinLength(3)]
        [Required]
        [Secret]
        public string SecurityCode { get; set; } = string.Empty;

        [Display(ResourceType = typeof(Resources), Name = nameof(Resources.AccountCreationParameters_EMail_Name))]
        public string EMail { get; set; } = string.Empty;

        [Display(ResourceType = typeof(Resources), Name = nameof(Resources.AccountCreationParameters_State_Name))]
        public AccountState State { get; set; }

        [Display(ResourceType = typeof(Resources), Name = nameof(Resources.AccountCreationParameters_AllowReservedName_Name))]
        public bool AllowReservedName { get; set; }

        [Browsable(false)]
        internal Func<string, bool, string?>? ValidateLoginName { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (!string.IsNullOrWhiteSpace(this.LoginName) && this.ValidateLoginName?.Invoke(this.LoginName, this.AllowReservedName) is { } error)
            {
                yield return new ValidationResult(error, [nameof(this.LoginName)]);
            }
        }
    }
}
