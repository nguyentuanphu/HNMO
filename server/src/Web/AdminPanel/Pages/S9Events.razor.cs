// <copyright file="S9Events.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using HNMO.Web.AdminPanel.Services;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for Season 9 events and Uruk Mountain encounters (<c>/s9-events</c>).
/// </summary>
public partial class S9Events : ComponentBase
{
    private SeasonNineEventsConfiguration? _configuration;
    private List<(S9InvasionScheduleEntry Entry, EventSwitch Switch)> _invasions = [];
    private GameConfiguration? _game;
    private EventSwitches _switches = new();
    private IReadOnlyList<(string Name, string Time)> _missedEvents = [];
    private EventSwitch _acheron = null!;
    private EventSwitch _arca = null!;
    private EventSwitch _ccs = null!;
    private EventSwitch _square = null!;
    private EventSwitch _uruk = null!;
    private PlugInSettingsEdit? _edit;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private string? _statusMessage;
    private bool _statusIsError;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private ILogger<S9Events> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync() => await this.LoadAsync().ConfigureAwait(true);

    private string ZoneHint => string.Format(L("In {0}.", "Theo {0}."), EventText.Zone(this._configuration?.TimeZone));

    private string AcheronSummary
    {
        get
        {
            var cfg = this._configuration!;
            return this.When(cfg.AcheronGuardianDailyTimes, cfg.AcheronGuardianActiveDays) + string.Format(
                L(" Players defend the obelisks for up to {0} minutes. {1}", " Người chơi bảo vệ tháp tối đa {0} phút. {1}"),
                cfg.AcheronGuardianDurationMinutes,
                this.Gets(L("After a victory every defender gets {0}.", "Khi thắng, mỗi người bảo vệ nhận {0}."), cfg.AcheronGuardianRewardCoins, cfg.AcheronGuardianRewardCoinType, cfg.AcheronGuardianRewardZen, cfg.AcheronGuardianRewardItemGroup, cfg.AcheronGuardianRewardItemNumber));
        }
    }

    private string ArcaSummary
    {
        get
        {
            var cfg = this._configuration!;
            return this.When(cfg.ArcaBattleDailyTimes, cfg.ArcaBattleActiveDays) + string.Format(
                L(" Guilds fight for up to {0} minutes. {1}", " Các bang hội đấu tối đa {0} phút. {1}"),
                cfg.ArcaBattleDurationMinutes,
                this.Gets(L("Every winner gets {0}.", "Mỗi người thắng nhận {0}."), cfg.ArcaBattleWinnerCoins, cfg.ArcaBattleWinnerCoinType, cfg.ArcaBattleWinnerZen));
        }
    }

    private string CcsSummary
    {
        get
        {
            var cfg = this._configuration!;
            var text = this.When(cfg.ChaosCastleSurvivalDailyTimes) + string.Format(
                L(" Players from level {0} fight for up to {1} minutes. {2}", " Người chơi từ cấp {0} đấu tối đa {1} phút. {2}"),
                cfg.ChaosCastleSurvivalMinLevel,
                cfg.ChaosCastleSurvivalDurationMinutes,
                this.Gets(L("The winner gets {0}.", "Người thắng nhận {0}."), cfg.ChaosCastleSurvivalWinnerCoins, cfg.ChaosCastleSurvivalWinnerCoinType, cfg.ChaosCastleSurvivalWinnerZen));
            return text + (cfg.ChaosCastleSurvivalFinalAwardItemGroup >= 0
                ? string.Format(L(" The final is on day {0} of the month; its champion also gets {1}.", " Chung kết vào ngày {0} trong tháng; nhà vô địch nhận thêm {1}."), cfg.ChaosCastleSurvivalFinalDay, this.Name(GamePictureKind.Item, cfg.ChaosCastleSurvivalFinalAwardItemGroup, cfg.ChaosCastleSurvivalFinalAwardItemNumber))
                : string.Format(L(" The final is on day {0} of the month.", " Chung kết vào ngày {0} trong tháng."), cfg.ChaosCastleSurvivalFinalDay));
        }
    }

    private string SquareSummary
    {
        get
        {
            var cfg = this._configuration!;
            var waves = Math.Clamp(cfg.TormentedSquareRoundsCount, 1, 15);
            return this.When(cfg.TormentedSquareDailyTimes) + string.Format(
                L(" Players from level {0} fight {1} waves of monsters, {2} minutes in all. {3}", " Người chơi từ cấp {0} đấu {1} đợt quái, tổng cộng {2} phút. {3}"),
                cfg.TormentedSquareMinLevel,
                waves,
                Math.Max(5, cfg.TormentedSquareRoundMinutes * waves),
                this.Gets(L("The best score gets {0}.", "Điểm cao nhất nhận {0}."), cfg.TormentedSquareWinnerCoins, cfg.TormentedSquareWinnerCoinType, cfg.TormentedSquareWinnerZen));
        }
    }

    private string UrukSummary
    {
        get
        {
            var cfg = this._configuration!;

            // The same rule as SeasonNineEventsPlugIn: so many of each of the three guards.
            var guards = SeasonNineEventsEngine.UrukMountainGuardMonsterIds.Count * Math.Clamp((cfg.UrukMountainGuardSpawnCount / 3) + 1, 1, 5);
            return string.Format(
                L("When Lord Silvester is hit, {0} guards come to help him, at most once every {1} seconds. {2}", "Khi Chúa Tể Silvester bị đánh, {0} hộ vệ đến giúp, tối đa mỗi {1} giây một lần. {2}"),
                guards,
                cfg.UrukMountainGuardCooldownSeconds,
                this.Gets(L("Whoever defeats him gets {0}, also while the guards are off.", "Người hạ hắn nhận {0}, kể cả khi hộ vệ đang tắt."), cfg.UrukMountainBossRewardCoins, cfg.UrukMountainBossRewardCoinType, cfg.UrukMountainBossRewardZen));
        }
    }

    private static string L(string en, string vi) => EventText.L(en, vi);

    private string InvasionSummary(S9InvasionScheduleEntry entry) =>
        this.When(entry.DailyTimes, entry.DayOfWeek is >= 0 and <= 6 ? ((DayOfWeek)entry.DayOfWeek).ToString() : null)
        + (entry.MapNumbers.Count == 0
            ? L(" There is no map, so no monster comes.", " Chưa có bản đồ nào nên không có quái xuất hiện.")
            : string.Format(
                L(" {0} × {1} on each of these maps: {2}. They stay {3} minutes.", " {0} × {1} trên mỗi bản đồ: {2}. Chúng ở lại {3} phút."),
                entry.MobCount,
                this.Name(GamePictureKind.Monster, 0, entry.MonsterNumber),
                EventText.And(entry.MapNumbers.Select(map => this.Name(GamePictureKind.Map, 0, map)).ToList()),
                entry.DurationMinutes));

    private string When(List<string> times, string? days = null) => EventText.Times(times) is { Length: > 0 } text
        ? string.Format(L("{0} {1} ({2}).", "{0} {1} ({2})."), EventText.Days(day => SeasonNineEventsEngine.IsDayAllowed(days, day)), text, EventText.Zone(this._configuration!.TimeZone))
        : L("There is no time, so it only starts with \"Start now\".", "Chưa có giờ nào, nên chỉ bắt đầu khi bấm \"Bắt đầu ngay\".");

    private string Gets(string text, int coins, CashShopCoinType coinType, uint zen, int itemGroup = -1, short itemNumber = 0) =>
        EventText.Reward(coins, coinType, zen, itemGroup >= 0 ? this.Name(GamePictureKind.Item, itemGroup, itemNumber) : null) is { Length: > 0 } reward
            ? string.Format(text, reward)
            : L("There is no reward.", "Không có phần thưởng.");

    private string Name(GamePictureKind kind, int group, int number) =>
        (this._game is null ? null : GameObjectChoice.Find(this._game, kind, group, number)?.DisplayName) ?? L("something unknown in this season", "thứ không có trong season này");

    private string EventName(string key) => key switch
    {
        "acheron" => L("Acheron Guardian", "Hộ Vệ Acheron"),
        "arca" => L("Arca Battle", "Chiến Trường Arca"),
        "ccs" => L("Chaos Castle Survival", "Hỗn Nguyên Lâu Sinh Tồn"),
        "tsquare" => L("Tormented Square", "Quảng Trường Đau Khổ"),
        _ => this._configuration?.Invasions.FirstOrDefault(entry => key == $"invasion:{entry.Id}") is { } invasion ? L(invasion.NameEn, invasion.NameVi) : L("Invasion", "Xâm lăng"),
    };

    private void CreateSwitches(SeasonNineEventsConfiguration cfg)
    {
        this._switches = new EventSwitches((() => this._isActive, isOn => this._isActive = isOn), (() => cfg.Enabled, isOn => cfg.Enabled = isOn));
        this._acheron = this._switches.Add(() => cfg.AcheronGuardianEnabled, isOn => cfg.AcheronGuardianEnabled = isOn);
        this._arca = this._switches.Add(() => cfg.ArcaBattleEnabled, isOn => cfg.ArcaBattleEnabled = isOn);
        this._ccs = this._switches.Add(() => cfg.ChaosCastleSurvivalEnabled, isOn => cfg.ChaosCastleSurvivalEnabled = isOn);
        this._square = this._switches.Add(() => cfg.TormentedSquareEnabled, isOn => cfg.TormentedSquareEnabled = isOn);
        this._uruk = this._switches.Add(() => cfg.UrukMountainBossGuardsEnabled, isOn => cfg.UrukMountainBossGuardsEnabled = isOn);
        this._invasions = cfg.Invasions
            .Select(entry => (entry, this._switches.Add(() => entry.Enabled, isOn => entry.Enabled = isOn, (() => cfg.InvasionManagerEnabled, isOn => cfg.InvasionManagerEnabled = isOn))))
            .ToList();
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<SeasonNineEventsConfiguration>(
                this.PersistenceContextProvider,
                typeof(SeasonNineEventsPlugIn),
                default).ConfigureAwait(true);
            this._edit = PlugInSettingsEdit.Of(typeof(SeasonNineEventsPlugIn), saved, isActive);
            this._isActive = isActive;
            var cfg = saved ?? new SeasonNineEventsConfiguration();
            this._configuration = JsonSerializer.Deserialize<SeasonNineEventsConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new SeasonNineEventsConfiguration();
            this._game = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
            this.CreateSwitches(this._configuration);
            this._missedEvents = SeasonNineEventsStore.Open(string.IsNullOrWhiteSpace(this._configuration.FileName) ? new SeasonNineEventsConfiguration().FileName : this._configuration.FileName)
                .Snapshot().MissedSlots.Select(missed => (this.EventName(missed.Key), missed.Value)).ToList();
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "Error loading Season 9 event settings.");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task TriggerEventNowAsync(string eventKey)
    {
        try
        {
            var contexts = (this.ServiceProvider.GetService<IList<IManageableServer>>() ?? [])
                .OfType<IGameServerContextProvider>()
                .Select(s => (IGameContext)s.Context)
                .ToList();
            var result = await SeasonNineEventsPlugIn.TriggerEventNowAsync(contexts, eventKey).ConfigureAwait(true);
            switch (result)
            {
                case "Ok":
                    this._statusIsError = false;
                    this._statusMessage = L("The event has started.", "Sự kiện đã bắt đầu.");
                    this.ToastService.ShowSuccess(this._statusMessage);
                    break;
                case "AlreadyRunning":
                    this._statusIsError = true;
                    this._statusMessage = L("That event is already running.", "Sự kiện này đang diễn ra.");
                    break;
                case "SeasonMismatch":
                    this._statusIsError = true;
                    this._statusMessage = L("This panel belongs to another season, and \"Only in Season 9\" is on.", "Bảng này thuộc season khác và \"Chỉ trong Season 9\" đang bật.");
                    break;
                case "ChannelOff":
                    this._statusIsError = true;
                    this._statusMessage = L("The channel for these events is off. Turn it on or choose another one.", "Kênh dành cho các sự kiện này đang tắt. Hãy bật kênh hoặc chọn kênh khác.");
                    break;
                default:
                    this._statusIsError = true;
                    this._statusMessage = L("Turn the event on and save first.", "Hãy bật sự kiện và lưu trước.");
                    break;
            }
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "S9Events.TriggerEventNowAsync failed");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        this._isSaving = true;
        this._statusMessage = null;
        this._statusIsError = false;
        try
        {
            this._switches.Apply();
            var hasOtherChanges = await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, this._isActive).ConfigureAwait(true);

            this._switches.Saved();
            this._statusMessage = L("Season 9 event settings saved.", "Đã lưu cấu hình sự kiện Season 9.");
            this.ToastService.ShowSuccess(this._statusMessage);
            if (hasOtherChanges)
            {
                await this.LoadAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            this._switches.TakeBack();
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "S9Events.SaveAsync failed");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
