// <copyright file="ActivityLog.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin panel viewer for <see cref="ActivityLogPlugIn"/> (ROADMAP 14.9).
/// </summary>
public partial class ActivityLog : ComponentBase
{
    private static readonly TimeZoneInfo SydneyZone = ResolveSydneyZone();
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
    private bool _showHelp;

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
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SydneyZone)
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
        return TimeZoneInfo.ConvertTimeToUtc(unspecified, SydneyZone);
    }

    private static TimeZoneInfo ResolveSydneyZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("AUS Eastern Standard Time");
        }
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

            var cfg = saved ?? new ActivityLogConfiguration();
            this._configuration = JsonSerializer.Deserialize<ActivityLogConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new ActivityLogConfiguration();
            this.ApplyFilter();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Activity Log settings.");
            this.ToastService.ShowError(ex.Message);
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
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(ActivityLogPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            this.ToastService.ShowSuccess(L("Saved activity log settings.", "Đã lưu cài đặt nhật ký."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Activity Log settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
