// <copyright file="S6Events.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.S6Events;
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
/// Admin configuration and control page for <see cref="S6EventsPlugIn"/> (<c>/s6-events</c>).
/// </summary>
public partial class S6Events : ComponentBase
{
    private const int SnowmanNumber = 467;
    private const int PandoraPickNumber = 41;
    private const int CardPieceNumber = 215;

    private S6EventsConfiguration? _configuration;
    private S6EventsState _state = new();
    private GameConfiguration? _game;
    private PlugInSettingsEdit? _edit;
    private bool _isActive;
    private EventSwitches _switches = new();
    private EventSwitch _lms = null!;
    private EventSwitch _loren = null!;
    private EventSwitch _blossom = null!;
    private EventSwitch _luckyCoin = null!;
    private EventSwitch _xmas = null!;
    private EventSwitch _mining = null!;
    private EventSwitch _rummy = null!;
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
    private ILogger<S6Events> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private string ZoneHint => string.Format(this.L("In {0}.", "Theo {0}."), EventText.Zone(this._configuration?.TimeZone));

    private IReadOnlyList<(string Name, string Time)> MissedEvents => this._state.MissedSlots
        .Select(missed => (missed.Key == "lms" ? this.L("Last Man Standing", "Chiến Trường Sinh Tử") : this.L("Loren Deep Assault", "Quái Xâm Lăng Loren Deep"), missed.Value))
        .ToList();

    private string LmsSummary
    {
        get
        {
            var cfg = this._configuration!;
            var item = cfg.LmsRewardItemGroup >= 0 && cfg.LmsRewardItemCount > 0 ? this.Name(GamePictureKind.Item, cfg.LmsRewardItemGroup, cfg.LmsRewardItemNumber) : null;
            var reward = EventText.Reward(cfg.LmsRewardCoins, cfg.LmsRewardCoinType, cfg.LmsRewardZen, item, cfg.LmsRewardItemCount);
            var text = this.When(cfg.LmsDailyTimes) + string.Format(
                this.L(
                    " Players from level {0} have {1} minutes to join, then at least {2} of them fight for up to {3} minutes. {4}",
                    " Người chơi từ cấp {0} có {1} phút để đăng ký, sau đó ít nhất {2} người đấu tối đa {3} phút. {4}"),
                cfg.LmsMinLevel,
                cfg.LmsRegistrationMinutes,
                cfg.LmsMinPlayers,
                cfg.LmsDurationMinutes,
                reward.Length > 0 ? string.Format(this.L("The winner gets {0}.", "Người thắng nhận {0}."), reward) : this.L("The winner gets nothing.", "Người thắng không nhận gì."));
            return cfg.LmsEntryFeeZen > 0
                ? text + string.Format(this.L(" Joining costs {0} Zen.", " Phí tham gia {0} Zen."), EventText.Amount(cfg.LmsEntryFeeZen))
                : text;
        }
    }

    private string LorenSummary
    {
        get
        {
            var cfg = this._configuration!;
            var all = Math.Max(0, cfg.LorenDeepCommonAssaultWeight) + Math.Max(0, cfg.LorenDeepSpecialRaidWeight);
            var special = all == 0 ? 0 : Math.Round(100d * Math.Max(0, cfg.LorenDeepSpecialRaidWeight) / all);
            return this.When(cfg.LorenDeepDailyTimes) + string.Format(
                this.L(
                    " Monsters attack {0} in three waves, for up to {1} minutes. {2}% of the attacks are special raids.",
                    " Quái tấn công {0} ba đợt, tối đa {1} phút. {2}% số lần là tập kích đặc biệt."),
                this.Name(GamePictureKind.Map, 0, cfg.LorenDeepMapNumber),
                cfg.LorenDeepDurationMinutes,
                special);
        }
    }

    private string XMasSummary
    {
        get
        {
            var cfg = this._configuration!;
            return string.Format(
                this.L(
                    "A blessing lasts {0} minutes. {1} can take one Snowman gift every {2} minutes.",
                    "Mỗi lần chúc phúc kéo dài {0} phút. {1} có thể nhận một món quà của Người Tuyết mỗi {2} phút."),
                (cfg.XMasBuffDurationSeconds / 60d).ToString("0.#", CultureInfo.CurrentCulture),
                cfg.XMasMinReset > 0 ? string.Format(this.L("Players with {0} resets or more", "Người chơi từ {0} lần reset"), cfg.XMasMinReset) : this.L("Every player", "Mỗi người chơi"),
                cfg.XMasGiftCooldownMinutes);
        }
    }

    private string MiningSummary
    {
        get
        {
            var cfg = this._configuration!;
            var chance = Math.Min(100d, 100d * cfg.MiningSmallRates.FirstOrDefault() / Math.Max(1, cfg.MiningChanceDenominator));
            return string.Format(
                this.L(
                    "The first dig at a small crystal brings Jewels of Bless in {0}% of the tries. Jewels repair the pick up to {1} durability.",
                    "Lần đào đầu tiên ở tinh thể nhỏ có {0}% cơ hội trúng Ngọc Ước Nguyện. Dùng ngọc để sửa cuốc tối đa {1} độ bền."),
                chance.ToString("0.#", CultureInfo.CurrentCulture),
                cfg.MiningRepairMaxDurability);
        }
    }

    private string RummySummary
    {
        get
        {
            var cfg = this._configuration!;
            var big = Math.Max(cfg.MuRummyRewardScoreFirst + 1, cfg.MuRummyRewardScoreSecond);
            return (cfg.MuRummyCardPieceDropRatePer10k > 0
                    ? string.Format(this.L("About 1 in {0} killed monsters drops a card piece.", "Khoảng 1 trong {0} quái bị hạ rơi một mảnh bài."), Math.Max(1, (int)Math.Round(10_000d / cfg.MuRummyCardPieceDropRatePer10k)).ToString("N0", CultureInfo.CurrentCulture))
                    : this.L("Monsters drop no card pieces.", "Quái không rơi mảnh bài."))
                + string.Format(
                    this.L(" {0} pieces make one deck. From {1} points a player gets the small prize, from {2} the big one.", " {0} mảnh ghép thành một bộ bài. Từ {1} điểm nhận giải nhỏ, từ {2} điểm nhận giải lớn."),
                    cfg.MuRummyRequiredPieces,
                    cfg.MuRummyRewardScoreFirst,
                    big);
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync() => await this.LoadAsync().ConfigureAwait(true);

    private string L(string en, string vi) => IsVi ? vi : en;

    /// <summary>
    /// An event about something this season doesn't have isn't shown, unless it's on, so that it can be turned off.
    /// </summary>
    private bool Shows(EventSwitch item, GamePictureKind kind, int group, int number) =>
        item.IsOn || item.WasOn || this._game is null || GameObjectChoice.Find(this._game, kind, group, number) is not null;

    private string Name(GamePictureKind kind, int group, int number) =>
        (this._game is null ? null : GameObjectChoice.Find(this._game, kind, group, number)?.DisplayName) ?? this.L("something unknown in this season", "thứ không có trong season này");

    private string When(List<string> times) => EventText.Times(times) is { Length: > 0 } text
        ? string.Format(this.L("Every day {0} ({1}).", "Mỗi ngày {0} ({1})."), text, EventText.Zone(this._configuration!.TimeZone))
        : this.L("There is no time, so it only starts with \"Start now\".", "Chưa có giờ nào, nên chỉ bắt đầu khi bấm \"Bắt đầu ngay\".");

    private string ExchangeSummary(short npc, int group, short number, List<S6ExchangeTier> tiers, string command) =>
        tiers.Count == 0
            ? this.L("There is no reward yet, so players can't trade anything.", "Chưa có phần thưởng nào nên người chơi không đổi được gì.")
            : string.Format(
                this.L("Players trade {0} × {1} at {2} or with {3}.", "Người chơi đổi {0} × {1} tại {2} hoặc bằng {3}."),
                EventText.Or(tiers.Select(tier => tier.RequiredCount).Order().Select(count => count.ToString(CultureInfo.CurrentCulture)).ToList()),
                this.Name(GamePictureKind.Item, group, number),
                this.Name(GamePictureKind.Npc, 0, npc),
                command);

    private void CreateSwitches(S6EventsConfiguration cfg)
    {
        this._switches = new EventSwitches((() => this._isActive, isOn => this._isActive = isOn), (() => cfg.Enabled, isOn => cfg.Enabled = isOn));
        this._lms = this._switches.Add(() => cfg.LmsEnabled, isOn => cfg.LmsEnabled = isOn);
        this._loren = this._switches.Add(() => cfg.LorenDeepEnabled, isOn => cfg.LorenDeepEnabled = isOn);
        this._blossom = this._switches.Add(() => cfg.CherryBlossomEnabled, isOn => cfg.CherryBlossomEnabled = isOn);
        this._luckyCoin = this._switches.Add(() => cfg.LuckyCoinEnabled, isOn => cfg.LuckyCoinEnabled = isOn);
        this._xmas = this._switches.Add(() => cfg.XMasEnabled, isOn => cfg.XMasEnabled = isOn);
        this._mining = this._switches.Add(() => cfg.MiningEnabled, isOn => cfg.MiningEnabled = isOn);
        this._rummy = this._switches.Add(() => cfg.MuRummyEnabled, isOn => cfg.MuRummyEnabled = isOn);
    }

    private void ReloadState()
    {
        var path = string.IsNullOrWhiteSpace(this._configuration?.FileName)
            ? new S6EventsConfiguration().FileName
            : this._configuration.FileName;
        this._state = S6EventsStore.Open(path).Snapshot();
    }

    private async Task TriggerLmsNowAsync()
    {
        try
        {
            var contexts = (this.ServiceProvider.GetService<IList<IManageableServer>>() ?? [])
                .OfType<IGameServerContextProvider>()
                .Select(s => (IGameContext)s.Context)
                .ToList();
            var result = await S6EventsPlugIn.TriggerLmsNowAsync(contexts).ConfigureAwait(true);
            switch (result)
            {
                case "Ok":
                    this._statusIsError = false;
                    this._statusMessage = this.L("LMS registration opened! Players can now join via /lms.", "Đã mở đăng ký LMS! Người chơi có thể gõ /lms để tham gia.");
                    this.ToastService.ShowSuccess(this._statusMessage);
                    break;
                case "AlreadyRunning":
                    this._statusIsError = true;
                    this._statusMessage = this.L("An LMS round is already active.", "Vòng đấu LMS hiện đang diễn ra.");
                    break;
                case "ChannelOff":
                    this._statusIsError = true;
                    this._statusMessage = this.L("The channel for these events is off. Turn it on or choose another one.", "Kênh dành cho các sự kiện này đang tắt. Hãy bật kênh hoặc chọn kênh khác.");
                    break;
                default:
                    this._statusIsError = true;
                    this._statusMessage = this.L("Turn Last Man Standing on and save first.", "Hãy bật Chiến Trường Sinh Tử và lưu trước.");
                    break;
            }
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "Error loading S6Events configuration.");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<S6EventsConfiguration>(
                this.PersistenceContextProvider,
                typeof(S6EventsPlugIn),
                default).ConfigureAwait(true);
            this._edit = PlugInSettingsEdit.Of(typeof(S6EventsPlugIn), saved, isActive);
            this._isActive = isActive;
            var cfg = saved ?? new S6EventsConfiguration();
            this._configuration = JsonSerializer.Deserialize<S6EventsConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new S6EventsConfiguration();
            this._game = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
            this.CreateSwitches(this._configuration);
            this.ReloadState();
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "S6Events.LoadAsync failed");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
        finally
        {
            this._isLoading = false;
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
            cfg.LmsRegistrationMinutes = Math.Clamp(cfg.LmsRegistrationMinutes, 1, 15);
            cfg.LmsDurationMinutes = Math.Clamp(cfg.LmsDurationMinutes, 1, 60);
            cfg.LorenDeepDurationMinutes = Math.Clamp(cfg.LorenDeepDurationMinutes, 5, 120);
            cfg.LmsMinPlayers = Math.Clamp(cfg.LmsMinPlayers, 2, 50);
            cfg.LmsMinLevel = Math.Clamp(cfg.LmsMinLevel, 1, 1000);

            var hasOtherChanges = await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, this._isActive).ConfigureAwait(true);

            this._switches.Saved();
            this._statusMessage = this.L("Season 6 event settings saved.", "Đã lưu cài đặt sự kiện Season 6.");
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
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "S6Events.SaveAsync failed");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task TriggerLorenDeepNowAsync()
    {
        try
        {
            var contexts = (this.ServiceProvider.GetService<IList<IManageableServer>>() ?? [])
                .OfType<IGameServerContextProvider>()
                .Select(s => (IGameContext)s.Context)
                .ToList();
            var result = await S6EventsPlugIn.TriggerLorenDeepNowAsync(contexts).ConfigureAwait(true);
            switch (result)
            {
                case "Ok":
                    this._statusIsError = false;
                    this._statusMessage = this.L("Loren Deep assault wave 1 launched on Valley of Loren!", "Đã phát động đợt 1 Loren Deep tại Thung Lũng Loren!");
                    this.ToastService.ShowSuccess(this._statusMessage);
                    break;
                case "AlreadyRunning":
                    this._statusIsError = true;
                    this._statusMessage = this.L("A Loren Deep assault is already active.", "Sự kiện Loren Deep đang diễn ra.");
                    break;
                case "ChannelOff":
                    this._statusIsError = true;
                    this._statusMessage = this.L("The channel for these events is off. Turn it on or choose another one.", "Kênh dành cho các sự kiện này đang tắt. Hãy bật kênh hoặc chọn kênh khác.");
                    break;
                default:
                    this._statusIsError = true;
                    this._statusMessage = this.L("Turn Loren Deep Assault on and save first.", "Hãy bật Quái Xâm Lăng Loren Deep và lưu trước.");
                    break;
            }
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "S6Events.TriggerLorenDeepNowAsync failed");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
    }
}
