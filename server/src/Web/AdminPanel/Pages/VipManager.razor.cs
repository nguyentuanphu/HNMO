// <copyright file="VipManager.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>Plain-language VIP configuration and attributed, reviewed changes to offline accounts.</summary>
public partial class VipManager
{
    private const int AuditPageSize = 25;
    private const int MaxAuditEntriesShown = 250;
    private const int DefaultOfferPrice = 100;
    private static readonly JsonSerializerOptions VipStateJsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly Dictionary<(VipLevel Level, int Index), string> _invalidOfferDays = new();
    private readonly Dictionary<(VipLevel Level, int Index), string> _invalidOfferPrices = new();
    private VipAdminSnapshot? _snapshot;
    private bool _initialClassicOptIn;
    private string _classicOptInChoice = string.Empty;
    private VipConfiguration _configuration = new();
    private PlugInSettingsEdit? _edit;
    private List<VipAuditEntry> _auditEntries = [];
    private string _auditFilter = string.Empty;
    private int _auditPage;
    private string _filter = string.Empty;
    private string _account = string.Empty;
    private string _reason = string.Empty;
    private int _levelId = 1;
    private int _days = 7;
    private int _offset;
    private bool _busy;
    private bool _loading = true;
    private bool _accessDenied;
    private bool _loadError;
    private bool _disposed;
    private bool _messageIsWarning;
    private string? _message;
    private ChangeDraft? _change;
    private VipLevel? _newLevel;
    private string? _confirmation;
    private DateTime? _currentUntil;

    /// <summary>Gets or sets the state file path override used to read <see cref="VipState.Audit"/> (tests only).</summary>
    internal static Func<string>? AuditStatePathForTests { get; set; }

    [Inject]
    private VipAdminOperations Operations { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations Plugins { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private ILogger<VipManager> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await this.LoadAsync(true).ConfigureAwait(true);
            if (!this._disposed)
            {
                this.StateHasChanged();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._disposed = true;

    private static bool Valid(VipConfiguration configuration)
        => configuration.Levels is { Count: > 0 and <= 12 }
        && configuration.Levels.Select(level => level.Id).Distinct().Count() == configuration.Levels.Count
        && configuration.Levels.All(level => level.Id is > 0 and <= 1000
            && !string.IsNullOrWhiteSpace(level.NameEn) && level.NameEn.Length <= 60
            && !string.IsNullOrWhiteSpace(level.NameVi) && level.NameVi.Length <= 60
            && level.ExperiencePercent is >= 0 and <= 10000 && level.ZenPercent is >= 0 and <= 10000
            && level.DailyCoins >= 0 && Enum.IsDefined(level.DailyCoinType) && level.Offers.Count is >= 1 and <= 4
            && level.Offers.Select(offer => offer.Days).Distinct().Count() == level.Offers.Count
            && level.Offers.All(offer => offer.Days is > 0 and <= 3650 && offer.Price is > 0 and <= int.MaxValue && Enum.IsDefined(offer.CoinType)));

    private static void RemoveInvalidEntriesForLevel(Dictionary<(VipLevel Level, int Index), string> map, VipLevel level)
    {
        foreach (var key in map.Keys.Where(k => ReferenceEquals(k.Level, level)).ToArray())
        {
            map.Remove(key);
        }
    }

    private static void ShiftInvalidEntriesAfterRemove(Dictionary<(VipLevel Level, int Index), string> map, VipLevel level, int removedIndex)
    {
        map.Remove((level, removedIndex));
        foreach (var key in map.Keys.Where(k => ReferenceEquals(k.Level, level) && k.Index > removedIndex).OrderBy(k => k.Index).ToArray())
        {
            var value = map[key];
            map.Remove(key);
            map[(level, key.Index - 1)] = value;
        }
    }

    private void SetStatus(string? message, bool isWarning = false)
    {
        this._message = message;
        this._messageIsWarning = isWarning && message is not null;
    }

    private bool IsSharedSettingsReadOnly
    {
        get
        {
            var hostMode = (this.Services.GetService(typeof(AdminWriteSettings)) as AdminWriteSettings)?.HostMode ?? HnmoHostMode.AllInOne;
            return hostMode == HnmoHostMode.Realm
                || (hostMode != HnmoHostMode.Shared && HnmoSeasonInstance.IsSplitSeasonSixEnabled());
        }
    }

    private bool HasOfferInputErrors() => this._invalidOfferDays.Count > 0 || this._invalidOfferPrices.Count > 0;

    private string ValidationErrorMessage()
    {
        if (this.HasOfferInputErrors())
        {
            return this.Name(
                $"{Resources.VipManagerInvalid} Enter valid whole numbers for offer days (1–3650) and price (at least 1 coin).",
                $"{Resources.VipManagerInvalid} Vui lòng nhập số nguyên hợp lệ cho số ngày (1–3650) và giá (tối thiểu 1 coin).");
        }

        if (this._configuration.Levels.Any(level => level.Offers.Count == 0))
        {
            return this.Name(
                $"{Resources.VipManagerInvalid} Each VIP level must keep 1 to 4 duration offers.",
                $"{Resources.VipManagerInvalid} Mỗi hạng VIP cần có từ 1 đến 4 gói thời hạn.");
        }

        if (this._configuration.Levels.Any(level => level.Offers.Any(offer => offer.Price <= 0)))
        {
            return this.Name(
                $"{Resources.VipManagerInvalid} Each offer price must be at least 1 coin.",
                $"{Resources.VipManagerInvalid} Giá mỗi gói phải từ 1 coin trở lên.");
        }

        return Resources.VipManagerInvalid;
    }

    private string Name(string english, string vietnamese) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? vietnamese : english;

    private string Sydney(DateTime utc) => CashShopHistoryText.Sydney(utc);

    private string Coin(CashShopCoinType coin) => coin switch
    {
        CashShopCoinType.WCoinC => Resources.VipManagerCoinC,
        CashShopCoinType.WCoinP => Resources.VipManagerCoinP,
        CashShopCoinType.GoblinPoints => Resources.VipManagerGoblin,
        _ => Resources.VipManagerInvalid,
    };

    private async Task LoadAsync(bool resetEditor)
    {
        if (this._busy || this._disposed)
        {
            return;
        }

        this._busy = true;
        this._accessDenied = false;
        this._loadError = false;
        try
        {
            await this.ReadAsync(resetEditor).ConfigureAwait(true);
            if (this._disposed)
            {
                return;
            }
        }
        catch (AdminOperationException exception) when (exception.Kind == AdminOperationErrorKind.Forbidden)
        {
            if (this._disposed)
            {
                return;
            }

            this._accessDenied = true;
            this._message = null;
        }
        catch (Exception exception)
        {
            if (this._disposed)
            {
                return;
            }

            this.Logger.LogError(exception, "VIP administration state could not be loaded.");
            this._loadError = true;
            this._message = Resources.VipManagerUnavailable;
        }
        finally
        {
            this._loading = false;
            this._busy = false;
        }
    }

    private async Task ReadAsync(bool resetEditor)
    {
        this._snapshot = await this.Operations.ReadAsync(this._filter, default, this._offset).ConfigureAwait(true);
        if (resetEditor)
        {
            this._configuration = JsonSerializer.Deserialize<VipConfiguration>(JsonSerializer.Serialize(this._snapshot.Configuration))!;
            this._initialClassicOptIn = this._configuration.ClassicOptIn;
            this._classicOptInChoice = this._configuration.ClassicOptInMigrated ? (this._configuration.ClassicOptIn ? "on" : "off") : string.Empty;
            if (!this._snapshot.IsActive)
            {
                this._configuration.Enabled = false;
            }

            var row = await PlugInSettings.ReadRowAsync(this.PersistenceContextProvider, typeof(VipPlugIn), default).ConfigureAwait(true);
            this._edit = new PlugInSettingsEdit(
                typeof(VipPlugIn),
                this._configuration,
                stored => PlugInSettings.Parse<VipConfiguration>(stored.CustomConfiguration),
                !string.IsNullOrWhiteSpace(row?.CustomConfiguration),
                this._snapshot.IsActive);
            this._invalidOfferDays.Clear();
            this._invalidOfferPrices.Clear();
        }

        if (!this._snapshot.Configuration.Levels.Any(level => level.Id == this._levelId))
        {
            this._levelId = this._snapshot.Configuration.Levels.FirstOrDefault()?.Id ?? 1;
        }

        this.LoadAuditHistory();
    }

    private IReadOnlyList<VipAuditEntry> FilteredAudit => string.IsNullOrWhiteSpace(this._auditFilter)
        ? this._auditEntries
        : this._auditEntries.Where(entry =>
            entry.LoginName.Contains(this._auditFilter.Trim(), StringComparison.OrdinalIgnoreCase)
            || entry.Action.Contains(this._auditFilter.Trim(), StringComparison.OrdinalIgnoreCase)
            || entry.Actor.Contains(this._auditFilter.Trim(), StringComparison.OrdinalIgnoreCase)
            || entry.Reason.Contains(this._auditFilter.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    private IReadOnlyList<VipAuditEntry> PagedAudit
    {
        get
        {
            var filtered = this.FilteredAudit;
            var maxPage = Math.Max(0, (filtered.Count - 1) / AuditPageSize);
            if (this._auditPage > maxPage)
            {
                this._auditPage = maxPage;
            }

            return filtered.Skip(this._auditPage * AuditPageSize).Take(AuditPageSize).ToList();
        }
    }

    private void LoadAuditHistory()
    {
        try
        {
            var path = AuditStatePathForTests?.Invoke() ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
            var state = HnmoStateStore.Open(path)?.ReadSection<VipState>("vip", VipStateJsonOptions);
            this._auditEntries = (state?.Audit ?? [])
                .OrderByDescending(entry => entry.AtUtc)
                .Take(MaxAuditEntriesShown)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            this.Logger.LogWarning(ex, "Could not load VIP audit history.");
            this._auditEntries = [];
        }
    }

    private void ChangeAuditPage(int delta)
    {
        var maxPage = Math.Max(0, (this.FilteredAudit.Count - 1) / AuditPageSize);
        this._auditPage = Math.Clamp(this._auditPage + delta, 0, maxPage);
    }

    private async Task PageAsync(int amount)
    {
        this._offset = Math.Max(0, this._offset + amount);
        await this.LoadAsync(false).ConfigureAwait(true);
    }

    private async Task SaveAsync()
    {
        if (this._busy)
        {
            return;
        }

        if (this.HasOfferInputErrors() || !Valid(this._configuration))
        {
            this.SetStatus(this.ValidationErrorMessage(), isWarning: true);
            return;
        }

        this._busy = true;
        using var pageSave = PageSave.Begin(this.Services, this.Navigation);
        var settingsSaved = false;
        var activationRequested = false;
        var targetActive = this._configuration.Enabled;
        try
        {
            // The switch is saved after the settings, so that a failure of the second step can be told from one of the first.
            var isActive = this._snapshot?.IsActive is true;
            if (!this._configuration.ClassicOptInMigrated && this._classicOptInChoice is "on" or "off")
            {
                this._configuration.ClassicOptIn = this._classicOptInChoice == "on";
                this._configuration.ClassicOptInMigrated = true;
            }
            else
            {
                this._configuration.ClassicOptInMigrated = this._configuration.ClassicOptInMigrated || this._configuration.ClassicOptIn != this._initialClassicOptIn;
            }

            await this._edit!.SaveAsync(this.PersistenceContextProvider, this.Plugins, this._configuration, isActive).ConfigureAwait(true);
            this._initialClassicOptIn = this._configuration.ClassicOptIn;
            this._classicOptInChoice = this._configuration.ClassicOptInMigrated ? (this._configuration.ClassicOptIn ? "on" : "off") : string.Empty;
            settingsSaved = true;
            if (isActive != targetActive)
            {
                activationRequested = true;
                var id = typeof(VipPlugIn).GUID;
                var activation = await this.Plugins.SetActiveAsync(id, targetActive, false, null, default).ConfigureAwait(true);
                if (activation["confirmationToken"]?.GetValue<string>() is { } token)
                {
                    await this.Plugins.SetActiveAsync(id, targetActive, true, token, default).ConfigureAwait(true);
                }
            }

            try
            {
                await this.ReadAsync(true).ConfigureAwait(true);
            }
            catch (Exception refreshException)
            {
                this.Logger.LogWarning(refreshException, "VIP settings were saved, but the page snapshot could not refresh.");
            }

            this.SetStatus(Resources.VipManagerSaved);
        }
        catch (Exception exception)
        {
            this.Logger.LogError(exception, "VIP settings could not be confirmed.");
            if (settingsSaved && activationRequested)
            {
                try
                {
                    await this.ReadAsync(true).ConfigureAwait(true);
                }
                catch (Exception refreshException)
                {
                    this.Logger.LogWarning(refreshException, "VIP state refresh failed after partial settings save.");
                }

                this.SetStatus(
                    targetActive
                        ? this.Name(
                            "Levels and prices were saved, but activating the VIP plug-in failed — new VIP purchases remain turned off until activation succeeds.",
                            "Các hạng và giá đã được lưu, nhưng việc kích hoạt plug-in VIP thất bại — người chơi vẫn chưa thể mua VIP mới cho tới khi kích hoạt thành công.")
                        : this.Name(
                            "Levels and prices were saved, but deactivating the VIP plug-in failed — the plug-in activation state did not change.",
                            "Các hạng và giá đã được lưu, nhưng việc tắt kích hoạt plug-in VIP thất bại — trạng thái bật/tắt của plug-in chưa thay đổi."),
                    isWarning: true);
            }
            else
            {
                this.SetStatus(exception is AdminOperationException { Kind: AdminOperationErrorKind.Conflict or AdminOperationErrorKind.InvalidInput or AdminOperationErrorKind.Forbidden } ? exception.Message : Resources.VipManagerUnavailable, isWarning: true);
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task PreviewAsync(bool remove)
    {
        if (this._busy || this._change is not null)
        {
            return;
        }

        if (this._snapshot?.IsActive != true)
        {
            this._message = Resources.VipManagerSaveFirst;
            return;
        }

        if (string.IsNullOrWhiteSpace(this._account) || this._account.Trim().Length > 10 || string.IsNullOrWhiteSpace(this._reason)
            || this._reason.Trim().Length > 500 || (!remove && (this._days is <= 0 or > 3650 || this._snapshot?.Configuration.Levels.All(level => level.Id != this._levelId) != false)))
        {
            this._message = Resources.VipManagerInvalid;
            return;
        }

        this._change = new(Guid.NewGuid(), this._account.Trim(), remove ? 0 : this._levelId, remove ? 0 : this._days, remove, this._reason.Trim());
        await this.ReviewAsync().ConfigureAwait(true);
    }

    private async Task RetryAsync() => await this.ReviewAsync().ConfigureAwait(true);

    private async Task ReviewAsync()
    {
        if (this._busy || this._change is not { } change)
        {
            return;
        }

        this._busy = true;
        try
        {
            var result = await this.ChangeAsync(change, false, null).ConfigureAwait(true);
            this._confirmation = result["confirmationToken"]?.GetValue<string>();
            var date = result["change"]?["currentExpiryUtc"]?.GetValue<string>();
            this._currentUntil = DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
            this._message = null;
        }
        catch (Exception exception)
        {
            this.Logger.LogError(exception, "VIP host preview could not be confirmed.");
            this._confirmation = null;
            this._message = Resources.VipManagerUnavailable;
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task ConfirmAsync()
    {
        if (this._busy || this._change is not { } change || this._confirmation is not { } confirmation)
        {
            return;
        }

        this._busy = true;
        this._confirmation = null;
        try
        {
            var result = await this.ChangeAsync(change, true, confirmation).ConfigureAwait(true);
            var status = result["status"]?.GetValue<string>();
            this._message = status switch
            {
                "Applied" => change.Remove ? Resources.VipManagerAppliedRemove : Resources.VipManagerAppliedGrant,
                "Online" => Resources.VipManagerOnline,
                "Pending" => Resources.VipManagerPending,
                _ => Resources.VipManagerConflict,
            };
            if (status is not ("Pending" or "Online"))
            {
                this._change = null;
            }

            try
            {
                await this.ReadAsync(false).ConfigureAwait(true);
            }
            catch (Exception exception)
            {
                // A failed list refresh must not turn an already confirmed result back into an uncertain change.
                this.Logger.LogWarning(exception, "The VIP change result is known, but the account list could not refresh.");
            }
        }
        catch (Exception exception)
        {
            // Preserve the stable operation even when only the response/audit completion was lost.
            this.Logger.LogError(exception, "VIP host change could not be confirmed; retry the same operation.");
            this._message = Resources.VipManagerUnavailable;
        }
        finally
        {
            this._busy = false;
        }
    }

    private ValueTask<JsonObject> ChangeAsync(ChangeDraft change, bool apply, string? confirmation)
        => this.Operations.ChangeAsync(change.Login, change.Id, change.Level, change.Days, change.Remove, change.Reason, apply, confirmation, default);

    private string ReviewText(ChangeDraft change)
        => change.Remove ? string.Format(Resources.VipManagerReviewRemoveText, change.Login)
            : string.Format(Resources.VipManagerReviewGrantText, change.Days, this.LevelName(change.Level), change.Login);

    private string LevelName(int id) =>
        this._snapshot?.Configuration.Levels.FirstOrDefault(level => level.Id == id) is { } level ? $"{this.Name(level.NameEn, level.NameVi)} ({id})" : id.ToString(CultureInfo.InvariantCulture);

    private string ActionName(string action) => action switch
    {
        "purchase" => this.Name("bought", "mua"),
        "grant" => this.Name("given for free", "tặng"),
        "remove" => this.Name("removed", "gỡ"),
        _ => action,
    };

    private string LevelText(VipLevel level)
    {
        var gains = new List<string>();
        if (level.ExperiencePercent > 0)
        {
            gains.Add(string.Format(this.Name("{0}% more experience", "thêm {0}% kinh nghiệm"), level.ExperiencePercent));
        }

        if (level.ZenPercent > 0)
        {
            gains.Add(string.Format(this.Name("{0}% more Zen", "thêm {0}% Zen"), level.ZenPercent));
        }

        if (level.DailyCoins > 0)
        {
            gains.Add(string.Format(this.Name("{0} every day", "{0} mỗi ngày"), EventText.Coins(level.DailyCoins, level.DailyCoinType)));
        }

        var offers = level.Offers.Select(offer => string.Format(this.Name("{0} days for {1}", "{0} ngày giá {1}"), offer.Days, EventText.Coins(offer.Price, offer.CoinType))).ToList();
        return (gains.Count == 0 ? this.Name("No advantage is set.", "Chưa có ưu đãi nào.") : string.Format(this.Name("Players get {0}.", "Người chơi được {0}."), EventText.And(gains)))
            + (offers.Count == 0 ? null : " " + string.Format(this.Name("Price: {0}.", "Giá: {0}."), EventText.Or(offers)));
    }

    private void CancelReview()
    {
        this._change = null;
        this._confirmation = null;
        this._currentUntil = null;
    }

    private void AddLevel()
    {
        if (this._configuration.Levels.Count >= 12)
        {
            return;
        }

        this._newLevel = new()
        {
            Id = this._configuration.Levels.Select(level => level.Id).DefaultIfEmpty().Max() + 1,
            NameEn = Resources.ResourceManager.GetString(nameof(Resources.VipManagerNewName), CultureInfo.GetCultureInfo("en"))!,
            NameVi = Resources.ResourceManager.GetString(nameof(Resources.VipManagerNewName), CultureInfo.GetCultureInfo("vi"))!,
            Offers = [new(7, DefaultOfferPrice, CashShopCoinType.WCoinC)],
        };
        this._configuration.Levels.Add(this._newLevel);
    }

    private void RemoveLevel(VipLevel level)
    {
        RemoveInvalidEntriesForLevel(this._invalidOfferDays, level);
        RemoveInvalidEntriesForLevel(this._invalidOfferPrices, level);
        this._configuration.Levels.Remove(level);
        this.RefreshOfferValidationStatus();
    }

    private void AddOffer(VipLevel level)
    {
        if (level.Offers.Count < 4)
        {
            var days = new[] { 7, 30, 90, 365 }.First(value => level.Offers.All(offer => offer.Days != value));
            level.Offers.Add(new(days, DefaultOfferPrice, CashShopCoinType.WCoinC));
            this.RefreshOfferValidationStatus();
        }
    }

    private void RemoveOffer(VipLevel level, int index)
    {
        if (index < 0 || index >= level.Offers.Count)
        {
            return;
        }

        level.Offers.RemoveAt(index);
        ShiftInvalidEntriesAfterRemove(this._invalidOfferDays, level, index);
        ShiftInvalidEntriesAfterRemove(this._invalidOfferPrices, level, index);
        this.RefreshOfferValidationStatus();
    }

    private string OfferDaysValue(VipLevel level, int index)
        => this._invalidOfferDays.TryGetValue((level, index), out var raw)
            ? raw
            : level.Offers[index].Days.ToString(CultureInfo.InvariantCulture);

    private string OfferPriceValue(VipLevel level, int index)
        => this._invalidOfferPrices.TryGetValue((level, index), out var raw)
            ? raw
            : level.Offers[index].Price.ToString(CultureInfo.InvariantCulture);

    private void OfferDays(VipLevel level, int index, ChangeEventArgs change)
    {
        var raw = change.Value?.ToString()?.Trim() ?? string.Empty;
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days))
        {
            this._invalidOfferDays.Remove((level, index));
            level.Offers[index] = level.Offers[index] with { Days = days };
        }
        else
        {
            this._invalidOfferDays[(level, index)] = raw;
        }

        this.RefreshOfferValidationStatus();
    }

    private void OfferPrice(VipLevel level, int index, ChangeEventArgs change)
    {
        var raw = change.Value?.ToString()?.Trim() ?? string.Empty;
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var price))
        {
            this._invalidOfferPrices.Remove((level, index));
            level.Offers[index] = level.Offers[index] with { Price = price };
        }
        else
        {
            this._invalidOfferPrices[(level, index)] = raw;
        }

        this.RefreshOfferValidationStatus();
    }

    private void RefreshOfferValidationStatus()
    {
        if (this.HasOfferInputErrors() || !Valid(this._configuration))
        {
            this.SetStatus(this.ValidationErrorMessage(), isWarning: true);
        }
        else if (this._messageIsWarning)
        {
            this.SetStatus(null);
        }
    }

    private void OfferCoin(VipLevel level, int index, ChangeEventArgs change)
    {
        if (Enum.TryParse<CashShopCoinType>(change.Value?.ToString(), out var coin) && Enum.IsDefined(coin))
        {
            level.Offers[index] = level.Offers[index] with { CoinType = coin };
        }
    }

    private sealed record ChangeDraft(Guid Id, string Login, int Level, int Days, bool Remove, string Reason);
}
