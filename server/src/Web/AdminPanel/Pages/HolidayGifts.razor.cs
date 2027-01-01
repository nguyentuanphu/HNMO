// <copyright file="HolidayGifts.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.HolidayGifts;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin Panel page "Holiday gifts" ("Quà lễ hội") for scheduling seasonal box drops,
/// giving gifts to online players, launching fireworks, and starting mini-games.
/// </summary>
public partial class HolidayGifts : ComponentBase
{
    private readonly List<GiftRow> _rows = [];
    private readonly List<GameMapDefinition> _maps = [];
    private readonly List<MiniGameButton> _events = [];
    private GameConfiguration? _config;
    private PlugInConfiguration? _plugInConfig;
    private PlugInSettingsEdit? _edit;
    private HolidayGiftsConfiguration _holidayConfig = new();
    private bool _loading = true;
    private bool _saving;
    private bool _confirmBusy;
    private string? _givingKey;
    private string? _statusMessage;
    private string? _errorMessage;
    private PendingGiveNow? _pendingGive;
    private PendingMiniGame? _pendingEvent;

    [Inject]
    private IDataSource<GameConfiguration> DataSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private GiftBoxAdminOperations GiftBoxOperations { get; set; } = null!;

    [Inject]
    private LiveGameOperations LiveOperations { get; set; } = null!;

    [Inject]
    private IEnumerable<IGameServer> GameServers { get; set; } = [];

    [Inject]
    private ILogger<HolidayGifts> Logger { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    internal static Func<bool>? ClassicOverrideForTests { get; set; }

    private static bool IsVi => string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

    private static string L(string en, string vi) => IsVi ? vi : en;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            this._config = await this.DataSource.GetOwnerAsync().ConfigureAwait(true);
            this._maps.Clear();
            this._maps.AddRange(this._config.Maps.Where(m => m.IsActive).OrderBy(m => m.Number));

            var plugInId = typeof(HolidayGiftsPlugIn).GUID;
            this._plugInConfig = this._config.PlugInConfigurations.FirstOrDefault(p => p.TypeId == plugInId);
            HolidayGiftsConfiguration? savedConfig = null;
            var isOn = this._plugInConfig?.IsActive ?? true;
            if (this._plugInConfig is not null && !string.IsNullOrWhiteSpace(this._plugInConfig.CustomConfiguration))
            {
                savedConfig = PlugInSettings.Parse<HolidayGiftsConfiguration>(this._plugInConfig.CustomConfiguration);
            }

            this._holidayConfig = savedConfig is not null
                ? new HolidayGiftsConfiguration
                {
                    Rules = savedConfig.Rules.Select(r => new HolidayGiftDropRule
                    {
                        Key = r.Key,
                        Enabled = r.Enabled,
                        DropRatePercent = r.DropRatePercent,
                        MapNumbers = [.. r.MapNumbers],
                        FirstDay = r.FirstDay,
                        LastDay = r.LastDay,
                    }).ToList(),
                }
                : new HolidayGiftsConfiguration();
            this._edit = PlugInSettingsEdit.Of(typeof(HolidayGiftsPlugIn), savedConfig, isOn, this._holidayConfig);

            var isClassic = ClassicOverrideForTests?.Invoke() ?? HnmoSeasonInstance.IsClassic;
            this._rows.Clear();
            foreach (var item in HolidayGiftsPlugIn.Catalog)
            {
                if (isClassic && !item.InClassic)
                {
                    continue;
                }

                var def = this._config.Items.FirstOrDefault(i => i.Group == item.Group && i.Number == item.Number);
                if (item.SeasonNineOnly && def is null)
                {
                    continue;
                }

                var isEmpty = def is null || !def.DropItems.Any(d => d.SourceItemLevel == item.Level);
                var rule = this._holidayConfig.Rules.FirstOrDefault(r => string.Equals(r.Key, item.Key, StringComparison.Ordinal))
                    ?? new HolidayGiftDropRule { Key = item.Key, Enabled = false, DropRatePercent = 1.0 };

                if (isEmpty)
                {
                    rule.Enabled = false;
                }

                var (displayName, filterName) = ResolveGiftName(item, def);
                var summary = BuildSummary(def, item.Level, isEmpty);
                this._rows.Add(new GiftRow(item, rule, isEmpty, displayName, filterName, summary));
            }

            await this.LoadMiniGamesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to load Holiday Gifts page.");
            this._errorMessage = L("Could not load holiday gift settings.", "Không thể tải cài đặt quà lễ hội.");
        }
        finally
        {
            this._loading = false;
        }
    }

    private static (string DisplayName, string FilterName) ResolveGiftName(HolidayGiftCatalogItem item, ItemDefinition? def)
    {
        var baseName = def?.Name.ToString();
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = item.Key;
        }

        if (item.Group == 14 && item.Number == 11)
        {
            var levelName = item.Level switch
            {
                0 => L("Box of Luck", "Hộp May Mắn"),
                1 => L("Star of Sacred Birth", "Ngôi sao may mắn"),
                2 => L("Heart of Love", "Trái tim tình yêu"),
                4 => L("Olive of Love", "Nhành Ô-liu tình yêu"),
                14 => L("Lucky Pouch (Blue)", "Túi may mắn (Xanh)"),
                15 => L("Lucky Pouch (Red)", "Túi may mắn (Đỏ)"),
                _ => baseName,
            };
            return (levelName, baseName);
        }

        return (baseName, baseName);
    }

    private static string BuildSummary(ItemDefinition? def, byte level, bool isEmpty)
    {
        if (isEmpty || def is null)
        {
            return string.Empty;
        }

        var groups = def.DropItems.Where(d => d.SourceItemLevel == level).ToList();
        if (groups.Count == 0)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        var nonMoneyGroups = groups.Where(g => g.ItemType != SpecialItemType.Money).OrderByDescending(g => g.Chance).ToList();
        foreach (var group in nonMoneyGroups)
        {
            var pct = FormatChance(group.Chance);
            var kind = group.ItemType == SpecialItemType.Excellent
                ? L("excellent", "hoàn hảo")
                : group.PossibleItems.Count > 0 && group.PossibleItems.All(IsJewel)
                    ? L("jewel", "ngọc")
                    : L("items", "vật phẩm");
            parts.Add($"{pct} {kind}");
        }

        var moneyGroups = groups.Where(g => g.ItemType == SpecialItemType.Money).OrderBy(g => g.MoneyAmount).ToList();
        if (moneyGroups.Count > 0)
        {
            var nonMoneyTotal = nonMoneyGroups.Sum(g => g.Chance);
            var moneyTotal = moneyGroups.Sum(g => g.Chance);
            var minZen = moneyGroups[0].MoneyAmount;
            var maxZen = moneyGroups[^1].MoneyAmount;
            var zenRange = minZen == maxZen
                ? string.Format(CultureInfo.CurrentUICulture, "{0:N0} zen", minZen)
                : string.Format(CultureInfo.CurrentUICulture, "{0:N0}–{1:N0} zen", minZen, maxZen);
            if (nonMoneyGroups.Count > 0 && nonMoneyTotal < 1.0 && nonMoneyTotal + moneyTotal > 1.001)
            {
                parts.Add(L($"else {zenRange}", $"còn lại {zenRange}"));
            }
            else
            {
                parts.Add($"{FormatChance(moneyTotal)} {zenRange}");
            }
        }

        return string.Join(", ", parts);
    }

    private static string FormatChance(double chance) => $"{Math.Round(chance * 100.0, 2):0.##}%";

    private static bool IsJewel(ItemDefinition item) =>
        (item.Group == 12 && item.Number == 15)
        || (item.Group == 14 && item.Number is 13 or 14 or 16 or 22 or 42)
        || item.Name.ValueInNeutralLanguage.Contains("Jewel", StringComparison.OrdinalIgnoreCase);

    private static string FormatEventName(string eventType) => eventType switch
    {
        "BloodCastle" => Resources.LeaderboardMiniGame_BloodCastle,
        "DevilSquare" => Resources.LeaderboardMiniGame_DevilSquare,
        "ChaosCastle" => Resources.LeaderboardMiniGame_ChaosCastle,
        "IllusionTemple" => Resources.LeaderboardMiniGame_IllusionTemple,
        "Doppelganger" => Resources.LeaderboardMiniGame_Doppelganger,
        "ImperialGuardian" => Resources.LeaderboardMiniGame_ImperialGuardian,
        _ => eventType,
    };

    private async Task LoadMiniGamesAsync()
    {
        this._events.Clear();
        var server = this.GameServers.FirstOrDefault();
        if (server is not IGameServerAdministration admin)
        {
            return;
        }

        try
        {
            var events = await admin.GetEventsAsync(CancellationToken.None).ConfigureAwait(true);
            foreach (var ev in events)
            {
                this._events.Add(new MiniGameButton(server.Id, ev.Type, FormatEventName(ev.Type), ev.Enabled, ev.Active));
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogDebug(ex, "Game server event list is unavailable.");
        }
    }

    private void ToggleMap(GiftRow row, int mapNumber, ChangeEventArgs e)
    {
        var checkedValue = e.Value as bool? ?? string.Equals(e.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (checkedValue)
        {
            if (!row.Rule.MapNumbers.Contains(mapNumber))
            {
                row.Rule.MapNumbers.Add(mapNumber);
            }
        }
        else
        {
            row.Rule.MapNumbers.Remove(mapNumber);
        }
    }

    private string FormatMapSummary(GiftRow row)
    {
        if (row.Rule.MapNumbers.Count == 0)
        {
            return L("All maps", "Mọi bản đồ");
        }

        var names = this._maps.Where(m => row.Rule.MapNumbers.Contains(m.Number)).Select(m => m.Name.ToString()).ToList();
        return names.Count switch
        {
            0 => L("All maps", "Mọi bản đồ"),
            <= 2 => string.Join(", ", names),
            _ => L($"{names.Count} maps selected", $"Đã chọn {names.Count} bản đồ"),
        };
    }

    private bool ValidateRows()
    {
        var ok = true;
        foreach (var row in this._rows)
        {
            row.RateError = null;
            row.DateError = null;
            if (!row.Rule.Enabled)
            {
                continue;
            }

            if (row.Rule.DropRatePercent is < 0 or > 100 || double.IsNaN(row.Rule.DropRatePercent))
            {
                row.RateError = L("Enter a rate between 0 and 100.", "Nhập tỉ lệ từ 0 đến 100.");
                ok = false;
            }

            if (DateOnly.TryParseExact(row.Rule.FirstDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                && DateOnly.TryParseExact(row.Rule.LastDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
                && end < start)
            {
                row.DateError = L("Last day cannot be before first day.", "Ngày kết thúc không được trước ngày bắt đầu.");
                ok = false;
            }
        }

        return ok;
    }

    private async Task SaveAsync()
    {
        this._statusMessage = null;
        this._errorMessage = null;
        if (!this.ValidateRows())
        {
            this._errorMessage = L("Please fix the highlighted fields before saving.", "Vui lòng sửa các ô báo lỗi trước khi lưu.");
            return;
        }

        this._saving = true;
        try
        {
            if (this._plugInConfig is null && this._config is not null)
            {
                var plugInId = typeof(HolidayGiftsPlugIn).GUID;
                using var writeCtx = this.PersistenceContextProvider.CreateNewConfigurationContext();
                var owner = await writeCtx.GetByIdAsync<GameConfiguration>(this._config.GetId()).ConfigureAwait(true);
                if (owner is not null)
                {
                    var existing = owner.PlugInConfigurations.FirstOrDefault(p => p.TypeId == plugInId);
                    if (existing is null)
                    {
                        existing = writeCtx.CreateNew<PlugInConfiguration>();
                        existing.TypeId = plugInId;
                        existing.IsActive = true;
                        owner.PlugInConfigurations.Add(existing);
                        await writeCtx.SaveChangesAsync().ConfigureAwait(true);
                    }

                    this._plugInConfig = existing;
                }
                else
                {
                    var context = await this.DataSource.GetContextAsync(CancellationToken.None).ConfigureAwait(true);
                    var cfg = context.CreateNew<PlugInConfiguration>();
                    cfg.TypeId = plugInId;
                    cfg.IsActive = true;
                    this._config.PlugInConfigurations.Add(cfg);
                    await context.SaveChangesAsync().ConfigureAwait(true);
                    this._plugInConfig = cfg;
                }
            }

            if (this._plugInConfig is null)
            {
                this._errorMessage = L("Could not save holiday gift settings.", "Không thể lưu cài đặt quà lễ hội.");
                return;
            }

            this._holidayConfig.Rules = this._rows.Select(r => r.Rule).ToList();
            if (this._edit is not null)
            {
                using var pageSave = PageSave.Begin(this.Services, this.Navigation);
                await this._edit.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, this._holidayConfig, isOn: true).ConfigureAwait(true);
            }
            this._statusMessage = L("Holiday gift drop settings saved.", "Đã lưu cài đặt rớt quà lễ hội.");
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to save holiday gift settings.");
            this._errorMessage = L("Could not save holiday gift settings.", "Không thể lưu cài đặt quà lễ hội.");
        }
        finally
        {
            this._saving = false;
        }
    }

    private async Task PreviewGiveNowAsync(GiftRow row)
    {
        this._givingKey = row.Item.Key;
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            var draft = new GiftBoxSendDraft(
                Guid.NewGuid(),
                GiftBoxAudienceKind.Online,
                string.Empty,
                null,
                row.DisplayName,
                row.DisplayName,
                $"Holiday gift: {row.DisplayName}",
                $"Quà lễ hội: {row.DisplayName}",
                new GiftCodeReward
                {
                    Items =
                    [
                        new GiftCodeItem
                        {
                            Group = row.Item.Group,
                            Number = row.Item.Number,
                            Level = row.Item.Level,
                            Count = 1,
                            Durability = 1,
                        },
                    ],
                },
                DateTime.UtcNow.AddDays(7),
                Bound: true);

            var reason = $"Holiday gift: {row.DisplayName}";
            var preview = await this.GiftBoxOperations.SendAsync(draft, reason, apply: false, confirmationToken: null, CancellationToken.None).ConfigureAwait(true);
            var token = preview["confirmationToken"]?.GetValue<string>();
            var recipientCount = preview["change"]?["count"]?.GetValue<int>() ?? preview["count"]?.GetValue<int>() ?? 0;
            this._pendingGive = new PendingGiveNow(row.DisplayName, recipientCount, draft, reason, token);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to prepare holiday gift send for {GiftKey}.", row.Item.Key);
            this._errorMessage = L("No online players to receive this gift, or the send could not be prepared.", "Không có người chơi nào đang online hoặc không thể chuẩn bị gửi quà.");
        }
        finally
        {
            this._givingKey = null;
        }
    }

    private async Task ConfirmGiveNowAsync()
    {
        if (this._pendingGive is not { } pending || this._confirmBusy)
        {
            return;
        }

        this._confirmBusy = true;
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            await this.GiftBoxOperations.SendAsync(pending.Draft, pending.Reason, apply: true, confirmationToken: pending.ConfirmationToken, CancellationToken.None).ConfigureAwait(true);
            this._statusMessage = L($"Sent {pending.GiftName} to {pending.OnlineCount} online player(s).", $"Đã gửi {pending.GiftName} cho {pending.OnlineCount} người chơi đang online.");
            this._pendingGive = null;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to confirm holiday gift send.");
            this._errorMessage = L("Could not send the holiday gift.", "Không thể gửi quà lễ hội.");
        }
        finally
        {
            this._confirmBusy = false;
        }
    }

    private async Task LaunchFireworksAsync(bool christmas)
    {
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            var count = 0;
            foreach (var server in this.GameServers)
            {
                if (server is IGameServerContextProvider contextProvider)
                {
                    count += await HolidayGiftsPlugIn.LaunchFireworksAsync(contextProvider.Context, christmas).ConfigureAwait(true);
                }
            }

            this._statusMessage = L($"Launched fireworks for {count} online player(s).", $"Đã bắn pháo hoa cho {count} người chơi đang online.");
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to launch fireworks.");
            this._errorMessage = L("Could not launch fireworks on the game server.", "Không thể bắn pháo hoa trên server game.");
        }
    }

    private async Task PreviewStartMiniGameAsync(MiniGameButton ev)
    {
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            var preview = await this.LiveOperations.StartEventAsync(ev.ServerId, ev.EventType, restart: false, apply: false, confirmationToken: null, CancellationToken.None).ConfigureAwait(true);
            var token = preview["confirmationToken"]?.GetValue<string>();
            this._pendingEvent = new PendingMiniGame(ev.ServerId, ev.EventType, ev.Label, token);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to preview mini-game start {EventType}.", ev.EventType);
            this._errorMessage = L("Could not prepare starting this mini-game.", "Không thể chuẩn bị mở mini-game này.");
        }
    }

    private async Task ConfirmStartMiniGameAsync()
    {
        if (this._pendingEvent is not { } pending || this._confirmBusy)
        {
            return;
        }

        this._confirmBusy = true;
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            await this.LiveOperations.StartEventAsync(pending.ServerId, pending.EventType, restart: false, apply: true, confirmationToken: pending.ConfirmationToken, CancellationToken.None).ConfigureAwait(true);
            this._statusMessage = L($"Started {pending.Label}.", $"Đã bắt đầu {pending.Label}.");
            this._pendingEvent = null;
            await this.LoadMiniGamesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to start mini-game {EventType}.", pending.EventType);
            this._errorMessage = L("Could not start this mini-game.", "Không thể mở mini-game này.");
        }
        finally
        {
            this._confirmBusy = false;
        }
    }

    private sealed class GiftRow(HolidayGiftCatalogItem item, HolidayGiftDropRule rule, bool isEmptyBox, string displayName, string filterName, string summary)
    {
        public HolidayGiftCatalogItem Item { get; } = item;

        public HolidayGiftDropRule Rule { get; } = rule;

        public bool IsEmptyBox { get; } = isEmptyBox;

        public string DisplayName { get; } = displayName;

        public string FilterName { get; } = filterName;

        public string Summary { get; } = summary;

        public string? RateError { get; set; }

        public string? DateError { get; set; }
    }

    private sealed record MiniGameButton(int ServerId, string EventType, string Label, bool Enabled, bool Active);

    private sealed record PendingGiveNow(string GiftName, int OnlineCount, GiftBoxSendDraft Draft, string Reason, string? ConfirmationToken);

    private sealed record PendingMiniGame(int ServerId, string EventType, string Label, string? ConfirmationToken);
}
