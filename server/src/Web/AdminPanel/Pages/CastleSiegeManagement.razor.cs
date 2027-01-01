// <copyright file="CastleSiegeManagement.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Displays and administers the local Castle Siege runtime.
/// </summary>
public partial class CastleSiegeManagement : ComponentBase
{
    private IReadOnlyList<CastleSiegeManagementGameServer> _servers = [];
    private CastleSiegeAdministrationSnapshot? _snapshot;
    private string? _statusMessage;
    private int? _selectedGameServerId;
    private CastleSiegeState _forcedState;
    private byte _chaosTax;
    private byte _storeTax;
    private int _huntTax;
    private bool _hasRewardItem;
    private byte _rewardItemGroup = 14;
    private short _rewardItemNumber = 13;
    private int _guildScoreWinner;
    private int _guildScoreMembers;
    private int _participantRewardMinSeconds;
    private bool _lordsMixEnabled;
    private int _lordsMixLimit;
    private LordsMixLimitPeriod _lordsMixLimitPeriod;
    private bool _isWorking;
    private GameConfiguration? _game;
    private CastleSiegeServerConfiguration? _serverConfig;
    private PlugInSettingsEdit? _serverConfigEdit;
    private bool _castleSiegePlugInActive = true;
    private GameWords _words = new(null);

    /// <summary>
    /// Gets or sets the Castle Siege management service.
    /// </summary>
    [Inject]
    public CastleSiegeManagementService ManagementService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the toast service.
    /// </summary>
    [Inject]
    public IToastService ToastService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the modal service.
    /// </summary>
    [Inject]
    public IModalService ModalService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the logger.
    /// </summary>
    [Inject]
    public ILogger<CastleSiegeManagement> Logger { get; set; } = null!;

    /// <summary>
    /// Gets or sets the guild name entered in the owner form.
    /// </summary>
    public string OwnerGuildName { get; set; } = string.Empty;

    [Inject]
    private AdminOperationExecutor Executor { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        if (this.ServiceProvider.GetService(typeof(IDataSource<GameConfiguration>)) is IDataSource<GameConfiguration> source)
        {
            this._game = await source.GetOwnerAsync().ConfigureAwait(true);
            this._words = new GameWords(this._game);
        }

        await this.LoadExtraPrizeAsync().ConfigureAwait(true);
        this._servers = this.ManagementService.AvailableGameServers;
        this._selectedGameServerId = this._servers.FirstOrDefault()?.Id;
        await this.RefreshAsync().ConfigureAwait(true);
    }

    private async Task LoadExtraPrizeAsync()
    {
        if (this.ServiceProvider.GetService(typeof(IPersistenceContextProvider)) is not IPersistenceContextProvider provider
            || this.ServiceProvider.GetService(typeof(PluginWriteOperations)) is not PluginWriteOperations)
        {
            this._serverConfig = null;
            this._serverConfigEdit = null;
            return;
        }

        var (exists, isActive, saved) = await PlugInSettings
            .ReadStoredAsync<CastleSiegeServerConfiguration>(provider, typeof(CastleSiegePlugIn), default)
            .ConfigureAwait(true);
        this._castleSiegePlugInActive = !exists || isActive;
        var shown = saved ?? new CastleSiegeServerConfiguration();
        this._serverConfig = shown;
        this._serverConfigEdit = PlugInSettingsEdit.Of(typeof(CastleSiegePlugIn), saved, this._castleSiegePlugInActive, shown);
    }

    private string GetNpcName(short monsterNumber) =>
        this._words.Name(GamePictureKind.Monster, 0, monsterNumber);

    private static string? GetErrorMessage(CastleSiegeAdministrationError error)
    {
        return error switch
        {
            CastleSiegeAdministrationError.None => null,
            CastleSiegeAdministrationError.InvalidState => Resources.CastleSiegeErrorInvalidState,
            CastleSiegeAdministrationError.NotInitialized => Resources.CastleSiegeErrorNotInitialized,
            CastleSiegeAdministrationError.GuildNameRequired => Resources.CastleSiegeErrorGuildNameRequired,
            CastleSiegeAdministrationError.GameServerContextRequired => Resources.CastleSiegeErrorGameServerContextRequired,
            CastleSiegeAdministrationError.GuildNotFound => Resources.CastleSiegeErrorGuildNotFound,
            CastleSiegeAdministrationError.OwnerChangeDuringBattle => Resources.CastleSiegeErrorOwnerChangeDuringBattle,
            CastleSiegeAdministrationError.ResetDuringActiveSiege => Resources.CastleSiegeErrorResetDuringActiveSiege,
            CastleSiegeAdministrationError.TaxOutOfRange => Resources.CastleSiegeErrorTaxOutOfRange,
            CastleSiegeAdministrationError.TaxChangeDuringBattle => Resources.CastleSiegeErrorTaxChangeDuringBattle,
            CastleSiegeAdministrationError.TributeClearDuringBattle => Resources.CastleSiegeErrorTributeClearDuringBattle,
            CastleSiegeAdministrationError.RegistrationChangeOutsideRegistration => Resources.CastleSiegeErrorRegistrationChangeOutsideRegistration,
            CastleSiegeAdministrationError.RegistrationMissing => Resources.CastleSiegeErrorRegistrationMissing,
            CastleSiegeAdministrationError.GameServerUnavailable => Resources.CastleSiegeErrorGameServerUnavailable,
            CastleSiegeAdministrationError.AllInOneDeploymentRequired => Resources.CastleSiegeErrorAllInOneDeploymentRequired,
            CastleSiegeAdministrationError.PlugInInactive => Resources.CastleSiegeErrorPlugInInactive,
            CastleSiegeAdministrationError.RewardOutOfRange => Resources.CastleSiegeErrorRewardOutOfRange,
            CastleSiegeAdministrationError.LordsMixOutOfRange => Resources.CastleSiegeErrorLordsMixOutOfRange,
            CastleSiegeAdministrationError.RewardItemNotFound => Resources.CastleSiegeErrorRewardItemNotFound,
            CastleSiegeAdministrationError.SaveFailed => Resources.CastleSiegeErrorSaveFailed,
            _ => Resources.CastleSiegeErrorUnexpected,
        };
    }

    private async Task OnServerChangedAsync(ChangeEventArgs eventArgs)
    {
        this._selectedGameServerId = int.TryParse(eventArgs.Value?.ToString(), out var gameServerId)
            ? gameServerId
            : null;
        await this.RefreshAsync().ConfigureAwait(true);
    }

    private async Task RefreshAsync()
    {
        if (this._isWorking)
        {
            return;
        }

        this._isWorking = true;
        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        try
        {
            await this.RefreshCoreAsync().ConfigureAwait(true);
        }
        finally
        {
            this._isWorking = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    private async Task RefreshCoreAsync()
    {
        if (this._selectedGameServerId is not { } gameServerId)
        {
            this._snapshot = null;
            this._statusMessage = null;
            return;
        }

        try
        {
            var result = await this.ManagementService.GetSnapshotAsync(gameServerId).ConfigureAwait(true);
            this._statusMessage = GetErrorMessage(result.Error);
            this._snapshot = result.Snapshot;
            if (this._statusMessage is null && this._snapshot is { } snapshot)
            {
                this._forcedState = snapshot.State;
                this._chaosTax = snapshot.ChaosTax;
                this._storeTax = snapshot.StoreTax;
                this._huntTax = snapshot.HuntTax;
                this._hasRewardItem = snapshot.RewardItemGroup is not null && snapshot.RewardItemNumber is not null;
                this._rewardItemGroup = snapshot.RewardItemGroup ?? 14;
                this._rewardItemNumber = snapshot.RewardItemNumber ?? 13;
                this._guildScoreWinner = snapshot.GuildScoreCastleSiege;
                this._guildScoreMembers = snapshot.GuildScoreCastleSiegeMembers;
                this._participantRewardMinSeconds = snapshot.ParticipantRewardMinSeconds;
                this._lordsMixEnabled = snapshot.LordsMixEnabled;
                this._lordsMixLimit = snapshot.LordsMixLimit;
                this._lordsMixLimitPeriod = snapshot.LordsMixLimitPeriod;
            }
        }
        catch (Exception exception)
        {
            this.Logger.LogError(exception, "The Castle Siege administration snapshot could not be refreshed.");
            this._snapshot = null;
            this._statusMessage = Resources.CastleSiegeErrorUnexpected;
        }
    }

    private Task ForceStateAsync()
    {
        return this.RunOperationAsync(
            () => this.ManagementService.ForceStateAsync(this._selectedGameServerId!.Value, this._forcedState),
            Resources.CastleSiegeStateScheduled);
    }

    private async Task SetOwnerAsync()
    {
        if (!string.IsNullOrWhiteSpace(this.OwnerGuildName)
            && !await this.ModalService.ShowQuestionAsync(
                    Resources.CastleSiegeConfirmOwnerTitle,
                    string.Format(Resources.CastleSiegeConfirmOwner, this.OwnerGuildName.Trim()))
                .ConfigureAwait(true))
        {
            return;
        }

        await this.RunOperationAsync(
            () => this.ManagementService.SetOwnerAsync(this._selectedGameServerId!.Value, this.OwnerGuildName),
            Resources.CastleSiegeOwnerUpdated).ConfigureAwait(true);
    }

    private async Task ResetCycleAsync()
    {
        if (!await this.ModalService.ShowQuestionAsync(
                Resources.CastleSiegeConfirmResetTitle,
                Resources.CastleSiegeConfirmReset)
            .ConfigureAwait(true))
        {
            return;
        }

        await this.RunOperationAsync(
            () => this.ManagementService.ResetCycleAsync(this._selectedGameServerId!.Value),
            Resources.CastleSiegeCycleReset).ConfigureAwait(true);
    }

    private Task SaveTaxesAsync()
    {
        return this.RunOperationAsync(
            () => this.ManagementService.SetTaxesAsync(this._selectedGameServerId!.Value, this._chaosTax, this._storeTax, this._huntTax),
            Resources.CastleSiegeTaxesUpdated);
    }

    private void AddRewardItem()
    {
        this._hasRewardItem = true;
    }

    private void ClearRewardItem()
    {
        this._hasRewardItem = false;
    }

    private async Task SaveRewardsAsync()
    {
        if (this._isWorking)
        {
            return;
        }

        byte? itemGroup = this._hasRewardItem ? this._rewardItemGroup : null;
        short? itemNumber = this._hasRewardItem ? this._rewardItemNumber : null;
        var extraChanged = this._serverConfig is not null
            && this._serverConfigEdit is not null
            && this._serverConfigEdit.IsChanged(this._serverConfig, this._castleSiegePlugInActive);
        this._isWorking = true;
        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        try
        {
            var result = await this.Executor.ExecuteAsync(
                AdminRoles.Operator,
                "castle_siege_set_rewards",
                new
                {
                    serverId = this._selectedGameServerId,
                    rewardItemGroup = itemGroup,
                    rewardItemNumber = itemNumber,
                    guildScoreCastleSiege = this._guildScoreWinner,
                    guildScoreCastleSiegeMembers = this._guildScoreMembers,
                    participantRewardMinSeconds = this._participantRewardMinSeconds,
                },
                _ => this.ManagementService.SetRewardsAsync(
                    this._selectedGameServerId!.Value,
                    itemGroup,
                    itemNumber,
                    this._guildScoreWinner,
                    this._guildScoreMembers,
                    this._participantRewardMinSeconds),
                default,
                r => r.IsSuccess).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                this.ToastService.ShowError(GetErrorMessage(result.Error) ?? Resources.CastleSiegeErrorUnexpected);
                return;
            }

            if (extraChanged)
            {
                if (this.ServiceProvider.GetService(typeof(IPersistenceContextProvider)) is not IPersistenceContextProvider provider
                    || this.ServiceProvider.GetService(typeof(PluginWriteOperations)) is not PluginWriteOperations pluginOps)
                {
                    this.ToastService.ShowError(Resources.CastleSiegeErrorSaveFailed);
                    return;
                }

                using var pageSave = PageSave.Begin(this.ServiceProvider, this.NavigationManager);
                var saveResult = await this._serverConfigEdit!.TrySaveAsync(
                    provider,
                    pluginOps,
                    this._serverConfig!,
                    this._castleSiegePlugInActive).ConfigureAwait(true);
                if (saveResult == PlugInSettingsSaveResult.Refused)
                {
                    this.ToastService.ShowError(EventText.L(
                        "The extra prize was changed elsewhere after you opened this page. Refresh to see the new values.",
                        "Quà tặng thêm đã được sửa ở nơi khác sau khi bạn mở trang. Hãy làm mới để xem giá trị mới."));
                    return;
                }

                await this.LoadExtraPrizeAsync().ConfigureAwait(true);
            }

            this.ToastService.ShowSuccess(Resources.CastleSiegeRewardsUpdated);
        }
        catch (AdminOperationException exception)
        {
            this.ToastService.ShowError(exception.Message);
        }
        catch (Exception exception)
        {
            this.Logger.LogError(exception, "A Castle Siege administration operation failed.");
            this.ToastService.ShowError(Resources.CastleSiegeErrorUnexpected);
        }
        finally
        {
            await this.RefreshCoreAsync().ConfigureAwait(true);
            this._isWorking = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    private Task SaveLordsMixAsync()
    {
        return this.RunOperationAsync(
            () => this.ManagementService.SetLordsMixAsync(this._selectedGameServerId!.Value, this._lordsMixEnabled, this._lordsMixLimit, this._lordsMixLimitPeriod),
            Resources.CastleSiegeLordsMixUpdated,
            new
            {
                serverId = this._selectedGameServerId,
                enabled = this._lordsMixEnabled,
                limit = this._lordsMixLimit,
                perSiegeCycle = this._lordsMixLimitPeriod == LordsMixLimitPeriod.SiegeCycle,
            });
    }

    private async Task ClearTributeAsync()
    {
        if (!await this.ModalService.ShowQuestionAsync(
                Resources.CastleSiegeConfirmClearTributeTitle,
                Resources.CastleSiegeConfirmClearTribute)
            .ConfigureAwait(true))
        {
            return;
        }

        await this.RunOperationAsync(
            () => this.ManagementService.ClearTributeAsync(this._selectedGameServerId!.Value),
            Resources.CastleSiegeTributeCleared).ConfigureAwait(true);
    }

    private async Task RemoveRegistrationAsync(Guid guildId, string guildName)
    {
        if (!await this.ModalService.ShowQuestionAsync(
                Resources.CastleSiegeConfirmRemoveRegistrationTitle,
                string.Format(Resources.CastleSiegeConfirmRemoveRegistration, guildName))
            .ConfigureAwait(true))
        {
            return;
        }

        await this.RunOperationAsync(
            () => this.ManagementService.RemoveRegistrationAsync(this._selectedGameServerId!.Value, guildId),
            Resources.CastleSiegeRegistrationRemoved,
            new { serverId = this._selectedGameServerId, guildId, guildName }).ConfigureAwait(true);
    }

    private async Task RunOperationAsync(
        Func<ValueTask<CastleSiegeAdministrationResult>> operation,
        string successMessage,
        object? arguments = null,
        [CallerMemberName] string operationName = "")
    {
        if (this._isWorking)
        {
            return;
        }

        this._isWorking = true;
        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        try
        {
            var operationId = operationName switch
            {
                nameof(this.ForceStateAsync) => "castle_siege_set_state",
                nameof(this.SetOwnerAsync) => "castle_siege_set_owner",
                nameof(this.ResetCycleAsync) => "castle_siege_reset_cycle",
                nameof(this.SaveTaxesAsync) => "castle_siege_set_taxes",
                nameof(this.SaveRewardsAsync) => "castle_siege_set_rewards",
                nameof(this.SaveLordsMixAsync) => "castle_siege_set_lords_mix",
                nameof(this.ClearTributeAsync) => "castle_siege_clear_tribute",
                nameof(this.RemoveRegistrationAsync) => "castle_siege_remove_registration",
                _ => throw new InvalidOperationException("Unknown Castle Siege panel action."),
            };
            var result = await this.Executor.ExecuteAsync(
                AdminRoles.Operator,
                operationId,
                arguments ?? new { serverId = this._selectedGameServerId, guildName = this.OwnerGuildName, state = this._forcedState.ToString(), chaosTax = this._chaosTax, storeTax = this._storeTax, huntTax = this._huntTax },
                _ => operation(),
                default,
                result => result.IsSuccess).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                this.ToastService.ShowSuccess(successMessage);
            }
            else
            {
                this.ToastService.ShowError(GetErrorMessage(result.Error) ?? Resources.CastleSiegeErrorUnexpected);
            }
        }
        catch (AdminOperationException exception)
        {
            this.ToastService.ShowError(exception.Message);
        }
        catch (Exception exception)
        {
            this.Logger.LogError(exception, "A Castle Siege administration operation failed.");
            this.ToastService.ShowError(Resources.CastleSiegeErrorUnexpected);
        }
        finally
        {
            await this.RefreshCoreAsync().ConfigureAwait(true);
            this._isWorking = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    internal static string FormatState(CastleSiegeState state, System.Globalization.CultureInfo? culture = null)
    {
        var vi = (culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        return state switch
        {
            CastleSiegeState.Idle1 => vi ? "Chờ (trước khi đăng ký)" : "Idle (before registration)",
            CastleSiegeState.RegisterGuild => vi ? "Đăng ký bang hội" : "Guild registration",
            CastleSiegeState.Idle2 => vi ? "Chờ (sau đăng ký bang)" : "Idle (after guild registration)",
            CastleSiegeState.RegisterMark => vi ? "Nộp ấn tín (Mark of Lord)" : "Mark registration",
            CastleSiegeState.Idle3 => vi ? "Chờ (trước thông báo)" : "Idle (before notify)",
            CastleSiegeState.Notify => vi ? "Thông báo công thành" : "Siege notice",
            CastleSiegeState.Ready => vi ? "Chuẩn bị (mở cổng)" : "Preparation (entry open)",
            CastleSiegeState.Start => vi ? "Đang công thành" : "Siege in progress",
            CastleSiegeState.End => vi ? "Kết thúc (tổng kết)" : "Ended (calculating results)",
            CastleSiegeState.EndCycle => vi ? "Hoàn tất chu kỳ" : "Cycle completed",
            _ => state.ToString(),
        };
    }
}
