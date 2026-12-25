// <copyright file="AutoPlay.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Unified AdminPanel page consolidating Ultimate Autoplay, Classic MU Helper, and <c>/offlevel</c> settings.
/// </summary>
public partial class AutoPlay : ComponentBase
{
    private UltimateAutoPlayConfiguration? _configuration;
    private bool _isActive = true;
    private bool _offlevelExists;
    private bool _offlevelActive;
    private bool _offlevelSavedActive;
    private bool _isLoading = true;
    private bool _isSaving;

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private ILogger<AutoPlay> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static IReadOnlyList<Function> Functions() =>
    [
        new("uap-mode-sparkle", L("Glowing trail on the ground", "Vệt sáng trên mặt đất"), L("Shows the way to monsters, quests and world bosses.", "Dẫn tới quái, nhiệm vụ và Boss thế giới."), c => c.SparkleGuide, (c, mode) => c.SparkleGuide = mode),
        new("uap-mode-extras", L("Trips to town", "Tự về thành"), L("With a full bag or without healing potions the character goes to Lorencia, sells junk and buys potions.", "Khi đầy túi hoặc hết bình máu, nhân vật về Lorencia bán đồ rác và mua bình máu."), c => c.ExtrasTown, (c, mode) => c.ExtrasTown = mode),
        new("uap-mode-potions", L("Mana and SD potions", "Bình Mana và SD"), L("Drinks them in time and buys new mana potions.", "Tự uống đúng lúc và mua thêm bình Mana."), c => c.ManaSdPotions, (c, mode) => c.ManaSdPotions = mode),
        new("uap-mode-jewel", L("Jewels into the Jewel Bank", "Gửi ngọc vào Ngân hàng ngọc"), L("Puts the jewels away before the bag is full.", "Cất ngọc trước khi đầy túi."), c => c.JewelDeposit, (c, mode) => c.JewelDeposit = mode),
        new("uap-mode-target", L("Clever targets and loot", "Chọn mục tiêu và nhặt đồ"), L("First the monster which attacks, first the rare items.", "Ưu tiên quái đang đánh mình và đồ hiếm."), c => c.TargetPriority, (c, mode) => c.TargetPriority = mode),
        new("uap-mode-patrol", L("Several hunting places", "Nhiều bãi săn"), L("Goes from place to place (2 to 8) when one is empty.", "Đổi giữa 2 đến 8 bãi khi hết quái."), c => c.Patrol, (c, mode) => c.Patrol = mode),
        new("uap-mode-survival", L("Flight from danger", "Chạy khi nguy hiểm"), L("Flees to Lorencia when nearly dead, and can go back after a death.", "Về Lorencia khi sắp chết và có thể quay lại sau khi chết."), c => c.Survival, (c, mode) => c.Survival = mode),
        new("uap-mode-boss", L("World bosses and quests", "Boss thế giới và nhiệm vụ"), L("Tells the player when a world boss appears on the map.", "Báo khi Boss thế giới xuất hiện trên bản đồ."), c => c.BossFocus, (c, mode) => c.BossFocus = mode),
        new("uap-mode-presets", L("Ready-made settings and counters", "Cài đặt có sẵn và bảng đếm"), L("Chooses the skill of the class, frees a stuck character, counts kills and EXP.", "Chọn kỹ năng theo lớp, gỡ nhân vật bị kẹt, đếm quái và EXP."), c => c.PresetsAndStats, (c, mode) => c.PresetsAndStats = mode),
    ];

    private static string Summary(UltimateAutoPlayConfiguration c)
    {
        var parts = Functions().GroupBy(f => f.Get(c)).Where(group => group.Key != UltimateFeatureMode.Off).OrderBy(group => group.Key)
            .Select(group => $"{ModeLabels().First(label => label.Mode == group.Key).Label}: {EventText.And(group.Select(f => f.Name).ToList())}.").ToList();
        return parts.Count == 0 ? L("Nobody may use any of the functions.", "Không ai được dùng tính năng nào.") : string.Join(" ", parts);
    }

    private static string HelperSummary(MuHelperConfiguration c)
    {
        var levels = string.Format(
            L("Characters from level {0} (with VIP from {1}) up to level {2} may use it.", "Nhân vật từ cấp {0} (có VIP: từ cấp {1}) đến cấp {2} được dùng."),
            c.MinLevel,
            c.GetMinimumLevel(true),
            c.MaxLevel);
        if (c.CostPerStage.Count == 0)
        {
            return levels + " " + L("There is no price, so it stops at the first payment.", "Chưa có giá nên sẽ dừng ở lần trả phí đầu tiên.");
        }

        return levels + " " + string.Format(
            L("At level 100 it costs {0} Zen every {1:0.##} minutes at first and {2} Zen in the end.", "Ở cấp 100, lúc đầu tốn {0} Zen mỗi {1:0.##} phút và cuối cùng là {2} Zen."),
            EventText.Amount(c.CostPerStage[0] * 100L),
            c.PayInterval.TotalMinutes,
            EventText.Amount(c.CostPerStage[^1] * 100L));
    }

    private static IEnumerable<(UltimateFeatureMode Mode, string Label)> ModeLabels() =>
    [
        (UltimateFeatureMode.Off, L("Nobody", "Không ai")),
        (UltimateFeatureMode.Free, L("Everyone", "Mọi người")),
        (UltimateFeatureMode.VipOnly, L("VIP from Bronze", "VIP từ Đồng")),
        (UltimateFeatureMode.HigherVip, L("VIP from Silver", "VIP từ Bạc")),
    ];

    private RenderFragment RenderModeSelect(string id, UltimateFeatureMode current, Action<UltimateFeatureMode> setter) => builder =>
    {
        builder.OpenElement(0, "select");
        builder.AddAttribute(1, "id", id);
        builder.AddAttribute(2, "class", "form-select form-select-sm");
        builder.AddAttribute(3, "value", (int)current);
        builder.AddAttribute(4, "title", L("Who may use this function", "Ai được dùng tính năng này"));
        builder.AddAttribute(5, "onchange", EventCallback.Factory.Create<ChangeEventArgs>(this, e =>
        {
            if (int.TryParse(e.Value?.ToString(), out var parsed) && Enum.IsDefined(typeof(UltimateFeatureMode), parsed))
            {
                setter((UltimateFeatureMode)parsed);
            }
        }));
        foreach (var (mode, label) in ModeLabels())
        {
            builder.OpenElement(6, "option");
            builder.AddAttribute(7, "value", (int)mode);
            builder.AddContent(8, label);
            builder.CloseElement();
        }

        builder.CloseElement();
    };

    // The game needs both values, so the page has one switch for them.
    private bool IsOn => this._isActive && this._configuration?.Enabled is true;

    private void SwitchOn(bool isOn)
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        configuration.Enabled = isOn;
        this._isActive |= isOn;
    }

    private void ApplyRecommendedSplit()
    {
        if (this._configuration is null)
        {
            return;
        }

        this.SwitchOn(true);
        this._configuration.SparkleGuide = UltimateFeatureMode.Free;
        this._configuration.ExtrasTown = UltimateFeatureMode.VipOnly;
        this._configuration.ManaSdPotions = UltimateFeatureMode.HigherVip;
        this._configuration.JewelDeposit = UltimateFeatureMode.HigherVip;
        this._configuration.TargetPriority = UltimateFeatureMode.HigherVip;
        this._configuration.Patrol = UltimateFeatureMode.HigherVip;
        this._configuration.Survival = UltimateFeatureMode.HigherVip;
        this._configuration.BossFocus = UltimateFeatureMode.HigherVip;
        this._configuration.PresetsAndStats = UltimateFeatureMode.HigherVip;
    }

    private void ApplyAllFree() => this.SetAllModes(UltimateFeatureMode.Free);

    private void ApplyAllHigherVip() => this.SetAllModes(UltimateFeatureMode.HigherVip);

    private void ApplyAllOff()
    {
        this.SetAllModes(UltimateFeatureMode.Off);
        if (this._configuration is not null)
        {
            this._configuration.Enabled = false;
        }
    }

    private void SetAllModes(UltimateFeatureMode mode)
    {
        if (this._configuration is null)
        {
            return;
        }

        this.SwitchOn(true);
        this._configuration.SparkleGuide = mode;
        this._configuration.ExtrasTown = mode;
        this._configuration.ManaSdPotions = mode;
        this._configuration.JewelDeposit = mode;
        this._configuration.TargetPriority = mode;
        this._configuration.Patrol = mode;
        this._configuration.Survival = mode;
        this._configuration.BossFocus = mode;
        this._configuration.PresetsAndStats = mode;
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, active, cfg) = await PlugInSettings.ReadStoredAsync<UltimateAutoPlayConfiguration>(
                this.PersistenceContextProvider,
                typeof(UltimateAutoPlayPlugIn),
                default).ConfigureAwait(true);
            this._isActive = active;
            this._configuration = cfg ?? new UltimateAutoPlayConfiguration();

            var gameConfiguration = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
            var offlevelRow = gameConfiguration?.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(OfflineLevelingChatCommandPlugIn).GUID);
            this._offlevelExists = offlevelRow is not null;
            if (offlevelRow is not null)
            {
                this._offlevelActive = this._offlevelSavedActive = offlevelRow.IsActive;
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Autoplay settings.");
            this._configuration = new UltimateAutoPlayConfiguration();
            this.ToastService.ShowError(ex.Message);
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
        using var pageSave = PageSave.Begin(this.Services, this.Navigation);
        try
        {
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(UltimateAutoPlayPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<UltimateAutoPlayConfiguration>(
                this.PersistenceContextProvider,
                typeof(UltimateAutoPlayPlugIn),
                default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            await this.LoadAsync().ConfigureAwait(true);
            this.ToastService.ShowSuccess(L("Saved Ultimate Autoplay settings.", "Đã lưu cài đặt Autoplay Toàn Diện."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Ultimate Autoplay settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task SaveOfflevelAsync()
    {
        if (!this._offlevelExists)
        {
            return;
        }

        this._isSaving = true;
        using var pageSave = PageSave.Begin(this.Services, this.Navigation);
        try
        {
            var id = typeof(OfflineLevelingChatCommandPlugIn).GUID;
            var preview = await this.PluginOperations.SetActiveAsync(id, this._offlevelActive, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.SetActiveAsync(id, this._offlevelActive, true, token, default).ConfigureAwait(true);
            }

            this._offlevelSavedActive = this._offlevelActive;
            this.ToastService.ShowSuccess(L("Saved /offlevel setting.", "Đã lưu cài đặt lệnh /offlevel."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving /offlevel setting.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private sealed record Function(string Id, string Name, string About, Func<UltimateAutoPlayConfiguration, UltimateFeatureMode> Get, Action<UltimateAutoPlayConfiguration, UltimateFeatureMode> Set);
}
