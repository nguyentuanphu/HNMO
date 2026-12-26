// <copyright file="ActivityLog.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin panel viewer for <see cref="ActivityLogPlugIn"/> (ROADMAP 14.9).
/// </summary>
public partial class ActivityLog : ComponentBase
{
    private ActivityLogConfiguration? _configuration;
    private IReadOnlyList<ActivityLogEntry> _entries = [];
    private string _accountFilter = string.Empty;
    private string _pairAccountFilter = string.Empty;
    private string _characterFilter = string.Empty;
    private string _itemFilter = string.Empty;
    private string _kindFilter = string.Empty;
    private string _pvpFilter = string.Empty;
    private string _fromSydneyText = string.Empty;
    private string _toSydneyText = string.Empty;
    private bool _isLoading = true;
    private bool _isSaving;
    private int _cleanupOlderThanDays = 90;
    private bool _isPreviewing;
    private bool _isCleaning;
    private string _cleanupConfirmText = string.Empty;
    private ArchivedActivityCleanupPreview? _cleanupPreview;
    private ArchivedActivityCleanupResult? _lastCleanupResult;
    private PlugInSettingsEdit? _edit;

    private int CleanupOlderThanDays
    {
        get => this._cleanupOlderThanDays;
        set
        {
            if (this._cleanupOlderThanDays != value)
            {
                this._cleanupOlderThanDays = value;
                this._cleanupPreview = null;
                this._cleanupConfirmText = string.Empty;
                this._lastCleanupResult = null;
            }
        }
    }

    /// <summary>Gets or sets optional account query parameter from URL (e.g., linked from Economy Dashboard).</summary>
    [SupplyParameterFromQuery(Name = "account")]
    public string? QueryAccount { get; set; }

    /// <summary>Gets or sets optional item query parameter from URL.</summary>
    [SupplyParameterFromQuery(Name = "item")]
    public string? QueryItem { get; set; }

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<ActivityLog> Logger { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    private bool IsSharedHostPanel
        => SeasonPanels.ForServices(this.ServiceProvider, this.Navigation.BaseUri, this.Navigation.Uri)
            .Any(p => p.IsCurrent && string.Equals(p.Season, SeasonPanels.SharedHost, StringComparison.OrdinalIgnoreCase));

    private bool IsCleanupConfirmed
    {
        get
        {
            var trimmed = this._cleanupConfirmText.Trim();
            return string.Equals(trimmed, "CLEANUP", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "DONDEP", StringComparison.OrdinalIgnoreCase);
        }
    }

    private bool CanRunCleanup
        => !this._isCleaning
            && this._cleanupPreview is { RowCount: > 0 }
            && this.IsCleanupConfirmed;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        if (!string.IsNullOrWhiteSpace(this.QueryAccount))
        {
            this._accountFilter = this.QueryAccount.Trim();
        }

        if (!string.IsNullOrWhiteSpace(this.QueryItem))
        {
            this._itemFilter = this.QueryItem.Trim();
        }

        await this.LoadAsync().ConfigureAwait(true);
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string SydneyTime(DateTime utc) =>
        HNMO.Interfaces.HostSettings.ConvertFromUtc(utc)
            .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string KindLabel(ActivityKind kind) => kind switch
    {
        ActivityKind.Trade => L("Trade", "Giao dịch"),
        ActivityKind.Drop => L("Drop", "Rớt đồ"),
        ActivityKind.Pickup => L("Pickup", "Nhặt đồ"),
        ActivityKind.ChaosMix => L("Chaos mix", "Xoay Chaos"),
        ActivityKind.NpcBuy => L("NPC buy", "Mua NPC"),
        ActivityKind.NpcSell => L("NPC sell", "Bán NPC"),
        ActivityKind.PersonalStore => L("Personal store", "Cửa hàng cá nhân"),
        ActivityKind.ItemMarket => L("Item market", "Chợ đồ"),
        ActivityKind.Administration => HNMO.Web.AdminPanel.Properties.Resources.VipActivityAdministration,
        ActivityKind.Loot or ActivityKind.Upgrade or ActivityKind.Consume or ActivityKind.Grant or ActivityKind.PvpKill
            => ActivityLabel($"ActivityLogKind{kind}"),
        _ => kind.ToString(),
    };

    /// <summary>The label of a PvP mode (English or Vietnamese).</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>The label.</returns>
    internal static string PvpModeLabel(ActivityPvpMode mode) => mode switch
    {
        ActivityPvpMode.Field => L("Field PK", "PK ngoài bãi"),
        ActivityPvpMode.Duel => L("Duel", "Đấu tay đôi"),
        ActivityPvpMode.Arena => L("Arena", "Đấu trường"),
        ActivityPvpMode.Siege => L("Castle Siege", "Công thành"),
        ActivityPvpMode.MiniGame => L("Mini-game", "Sự kiện mini-game"),
        ActivityPvpMode.GuildWar => L("Guild war", "Chiến tranh bang hội"),
        _ => mode.ToString(),
    };

    /// <summary>Builds the store query of the page's filters.</summary>
    /// <param name="account">Account login (primary or partner).</param>
    /// <param name="pairAccount">A second account login: with <paramref name="account"/>, only entries between exactly these two.</param>
    /// <param name="character">Character name (primary or partner).</param>
    /// <param name="item">Item text or GUID.</param>
    /// <param name="kind">The activity type, as the select's value; empty for all.</param>
    /// <param name="pvpMode">The PvP mode, as the select's value; empty for all.</param>
    /// <param name="fromUtc">The start.</param>
    /// <param name="toUtc">The end.</param>
    /// <returns>The query.</returns>
    internal static ActivityLogQuery BuildQuery(string account, string pairAccount, string character, string item, string kind, string pvpMode, DateTime? fromUtc, DateTime? toUtc) => new()
    {
        Account = account,
        PairAccount = pairAccount,
        Character = character,
        Item = item,
        Kind = Enum.TryParse<ActivityKind>(kind, out var k) ? k : null,
        PvpMode = Enum.TryParse<ActivityPvpMode>(pvpMode, out var mode) && Enum.IsDefined(mode) ? mode : null,
        FromUtc = fromUtc,
        ToUtc = toUtc,
        MaxResults = 250,
    };

    private static string ActivityLabel(string key)
        => HNMO.Web.AdminPanel.Properties.Resources.ResourceManager.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string FormatActor(string account, string character)
    {
        if (string.IsNullOrEmpty(account) && string.IsNullOrEmpty(character))
        {
            return "-";
        }

        return string.IsNullOrEmpty(account)
            ? character
            : string.IsNullOrEmpty(character)
                ? account
                : $"{account} ({character})";
    }

    private static DateTime? ParseSydneyInput(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string[] formats =
        [
            "yyyy-MM-dd HH:mm:ss",
            "yyyy-MM-dd HH:mm",
            "yyyy-MM-ddTHH:mm",
            "yyyy-MM-dd",
        ];

        if (!DateTime.TryParseExact(text.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return null;
        }

        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return HNMO.Interfaces.HostSettings.ConvertToUtc(unspecified);
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, _, saved) = await PlugInSettings.ReadStoredAsync<ActivityLogConfiguration>(
                this.PersistenceContextProvider,
                typeof(ActivityLogPlugIn),
                default).ConfigureAwait(true);

            this._edit = PlugInSettingsEdit.Of(typeof(ActivityLogPlugIn), saved, true);
            var cfg = saved ?? new ActivityLogConfiguration();
            this._configuration = JsonSerializer.Deserialize<ActivityLogConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new ActivityLogConfiguration();
            this.ApplyFilter();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Activity Log settings.");
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void ApplyFilter()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        var fromUtc = ParseSydneyInput(this._fromSydneyText);
        var toUtc = ParseSydneyInput(this._toSydneyText);
        if (toUtc is { } upper && this._toSydneyText.Trim().Length == 10)
        {
            // Whole-day date-only filter should include up to 23:59:59 of that Sydney day.
            toUtc = upper.AddDays(1).AddSeconds(-1);
        }

        this._entries = ActivityLogStore.Open(cfg.FileName).Query(
            BuildQuery(this._accountFilter, this._pairAccountFilter, this._characterFilter, this._itemFilter, this._kindFilter, this._pvpFilter, fromUtc, toUtc));
    }

    private void ClearFilter()
    {
        this._accountFilter = string.Empty;
        this._pairAccountFilter = string.Empty;
        this._characterFilter = string.Empty;
        this._itemFilter = string.Empty;
        this._kindFilter = string.Empty;
        this._pvpFilter = string.Empty;
        this._fromSydneyText = string.Empty;
        this._toSydneyText = string.Empty;
        this.ApplyFilter();
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, true).ConfigureAwait(true);

            this.ToastService.ShowSuccess(L("Saved activity log settings.", "Đã lưu cài đặt nhật ký."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Activity Log settings.");
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger));
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task PreviewCleanupAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        this._isPreviewing = true;
        this._lastCleanupResult = null;
        try
        {
            var store = ActivityLogStore.Open(cfg.FileName);
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(store.FilePath);
            var season = HnmoSeasonInstance.Describe(HnmoSeasonInstance.Current).DisplayName;
            this._cleanupPreview = backend is IArchivedActivityCleanupBackend cleanup
                ? await cleanup.PreviewArchivedActivityAsync(season, this._cleanupOlderThanDays).ConfigureAwait(true)
                : new ArchivedActivityCleanupPreview(season, 0, 0);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error previewing archived activity cleanup.");
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger));
        }
        finally
        {
            this._isPreviewing = false;
        }
    }

    private async Task RunCleanupAsync()
    {
        if (this._configuration is not { } cfg || !this.CanRunCleanup)
        {
            return;
        }

        this._isCleaning = true;
        try
        {
            var store = ActivityLogStore.Open(cfg.FileName);
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(store.FilePath);
            if (backend is not IArchivedActivityCleanupBackend cleanup)
            {
                throw new NotSupportedException(L(
                    "Archived activity cleanup requires a PostgreSQL database backend.",
                    "Dọn dẹp nhật ký lưu trữ cần cơ sở dữ liệu PostgreSQL."));
            }

            var season = HnmoSeasonInstance.Describe(HnmoSeasonInstance.Current).DisplayName;
            var settingsFile = this.ServiceProvider.GetService<IHostSettingsService>()?.SettingsFilePath
                ?? Path.Combine("save", "hnmo-settings.json");
            var saveDir = Path.GetDirectoryName(Path.GetFullPath(settingsFile)) ?? ".";
            var backupDir = Path.Combine(saveDir, "backups");
            var result = await cleanup.CleanupArchivedActivityAsync(season, backupDir, this._cleanupOlderThanDays).ConfigureAwait(true);
            this._lastCleanupResult = result;
            this._cleanupPreview = null;
            this._cleanupConfirmText = string.Empty;
            this.ToastService.ShowSuccess(L(
                $"Backed up and deleted {result.DeletedRows} archived rows ({result.BackupFileName}).",
                $"Đã sao lưu và xoá {result.DeletedRows} dòng lưu trữ ({result.BackupFileName})."));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error cleaning up archived activity rows.");
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger));
        }
        finally
        {
            this._isCleaning = false;
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:F1} KB";
        }

        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }
}
