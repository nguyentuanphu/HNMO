// <copyright file="SeasonPlan.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration and live stage toggle page for <see cref="SeasonPlanPlugIn"/>.
/// </summary>
public partial class SeasonPlan : ComponentBase
{
    private const string DateFormat = "yyyy-MM-ddTHH:mm";
    private SeasonPlanConfiguration? _configuration;
    private IReadOnlyList<WorldBossDefinition> _bosses = [];
    private SeasonStageDefinition? _new;
    private Dictionary<string, DateTime> _unlocked = new(StringComparer.OrdinalIgnoreCase);
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<SeasonPlan> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string GateName(SeasonFeatureGate gate) => gate switch
    {
        SeasonFeatureGate.ItemPlus10To15 => L("Items from +10 to +15", "Ép đồ từ +10 đến +15"),
        SeasonFeatureGate.MasterLevels => L("Master levels", "Cấp Master"),
        SeasonFeatureGate.Harmony => L("Jewel of Harmony", "Đá Tạo Hóa (Harmony)"),
        SeasonFeatureGate.Wing2 => L("Second wings", "Cánh cấp 2"),
        SeasonFeatureGate.Fenrir => L("Fenrir", "Sói Tinh (Fenrir)"),
        SeasonFeatureGate.Items380 => L("Options for level 380 items", "Dòng tím cho đồ 380"),
        SeasonFeatureGate.Wing3 => L("Third wings", "Cánh cấp 3"),
        _ => gate.ToString(),
    };

    private static void ChangeGate(SeasonStageDefinition stage, SeasonFeatureGate gate, bool isAdded)
    {
        stage.Unlocks.Remove(gate);
        if (isAdded)
        {
            stage.Unlocks.Add(gate);
        }
    }

    private TimeZoneInfo Zone() =>
        TimeZoneInfo.TryFindSystemTimeZoneById(this._configuration?.TimeZone ?? string.Empty, out var zone) ? zone : TimeZoneInfo.Utc;

    private string LocalTime(DateTime utc, string format = "yyyy-MM-dd HH:mm") =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), this.Zone()).ToString(format, CultureInfo.InvariantCulture);

    private string DateValue(SeasonStageDefinition stage) => stage.UnlockAtUtc is { } utc ? this.LocalTime(utc, DateFormat) : string.Empty;

    private void ChangeDate(SeasonStageDefinition stage, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            stage.UnlockAtUtc = null;
        }
        else if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            // An hour which the change to summer time leaves out counts as the hour after it.
            var zone = this.Zone();
            local = DateTime.SpecifyKind(zone.IsInvalidTime(local) ? local.AddHours(1) : local, DateTimeKind.Unspecified);
            stage.UnlockAtUtc = TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }
    }

    private string BossName(string id) =>
        this._bosses.FirstOrDefault(boss => string.Equals(boss.Id, id.Trim(), StringComparison.OrdinalIgnoreCase)) is { } boss
            ? L(boss.NameEn, boss.NameVi)
            : string.Format(L("{0} (not in the list of world bosses)", "{0} (không có trong danh sách boss thế giới)"), id);

    private string Rules(SeasonStageDefinition stage)
    {
        var when = new List<string>();
        if (stage.UnlockAtUtc is { } utc)
        {
            when.Add(string.Format(L("on {0}", "ngày {0}"), this.LocalTime(utc)));
        }

        if (!string.IsNullOrWhiteSpace(stage.RequiredBossId))
        {
            when.Add(string.Format(L("after {0} was defeated {1} time(s)", "sau khi hạ {0} {1} lần"), this.BossName(stage.RequiredBossId), Math.Max(1, stage.RequiredBossKills)));
        }

        if (stage.RequiredPlayerLevel > 0 && stage.RequiredPlayersCount > 0)
        {
            when.Add(string.Format(L("when {0} player(s) have level {1}", "khi {0} người chơi đạt cấp {1}"), stage.RequiredPlayersCount, stage.RequiredPlayerLevel));
        }

        var opens = stage.Unlocks.Count == 0
            ? L("Opens nothing new.", "Không mở nội dung mới.")
            : string.Format(L("Opens: {0}.", "Mở: {0}."), EventText.And(stage.Unlocks.Select(GateName).ToList()));
        return when.Count == 0
            ? opens + " " + L("Begins only when you open it.", "Chỉ bắt đầu khi bạn tự mở.")
            : opens + " " + string.Format(L("Begins {0}.", "Bắt đầu {0}."), EventText.Or(when));
    }

    private string Summary()
    {
        var stages = this._configuration?.Stages ?? [];
        var closed = stages.Where(stage => !this._unlocked.ContainsKey(stage.Id)).ToList();
        var gates = closed.SelectMany(stage => stage.Unlocks).Distinct()
            .Where(gate => !stages.Any(stage => stage.Unlocks.Contains(gate) && this._unlocked.ContainsKey(stage.Id)))
            .Order().Select(GateName).ToList();
        var count = string.Format(L("{0} of {1} stage(s) are open.", "Đã mở {0} trên {1} giai đoạn."), stages.Count - closed.Count, stages.Count);
        return gates.Count == 0
            ? count + " " + L("Nothing is closed for players.", "Không có gì bị khóa với người chơi.")
            : count + " " + string.Format(L("Closed for players while the plan is on: {0}.", "Bị khóa với người chơi khi lộ trình bật: {0}."), EventText.And(gates));
    }

    private void AddStage()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        var next = cfg.Stages.Count + 1;
        while (cfg.Stages.Any(stage => string.Equals(stage.Id, $"stage-{next}", StringComparison.OrdinalIgnoreCase)))
        {
            next++;
        }

        this._new = new SeasonStageDefinition { Id = $"stage-{next}", NameEn = $"Stage {next}", NameVi = $"Giai đoạn {next}" };
        cfg.Stages.Add(this._new);
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<SeasonPlanConfiguration>(
                this.PersistenceContextProvider,
                typeof(SeasonPlanPlugIn),
                default).ConfigureAwait(true);

            this._isActive = isActive;
            var cfg = saved ?? new SeasonPlanConfiguration();
            cfg = JsonSerializer.Deserialize<SeasonPlanConfiguration>(JsonSerializer.Serialize(cfg)) ?? new SeasonPlanConfiguration();
            this._configuration = cfg;
            this._new = null;
            this.ReadUnlocked(cfg);

            var (_, _, bosses) = await PlugInSettings.ReadStoredAsync<WorldBossesConfiguration>(this.PersistenceContextProvider, typeof(WorldBossesPlugIn), default).ConfigureAwait(true);
            this._bosses = (bosses ?? new WorldBossesConfiguration()).Bosses.Where(boss => !string.IsNullOrWhiteSpace(boss.Id)).ToList();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Season Plan.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void ReadUnlocked(SeasonPlanConfiguration cfg) =>
        this._unlocked = SeasonPlanStore.Open(cfg.FileName).Read(d => new Dictionary<string, DateTime>(d.UnlockedStages, StringComparer.OrdinalIgnoreCase));

    private void ToggleUnlock(string stageId, bool unlock)
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        try
        {
            var engine = new SeasonPlanEngine(cfg, SeasonPlanStore.Open(cfg.FileName), enabled: true);
            engine.SetStageUnlocked(stageId, unlock, DateTime.UtcNow);

            // Only what is open is read again, so that changes which aren't saved yet stay on the page.
            this.ReadUnlocked(cfg);
            this.ToastService.ShowSuccess(unlock ? L("The stage is open.", "Đã mở giai đoạn.") : L("The stage is closed.", "Đã khóa giai đoạn."));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error changing a stage of the Season Plan.");
            this.ToastService.ShowError(ex.Message);
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        if (cfg.Stages.Any(stage => string.IsNullOrWhiteSpace(stage.Id))
            || cfg.Stages.DistinctBy(stage => stage.Id, StringComparer.OrdinalIgnoreCase).Count() != cfg.Stages.Count)
        {
            this.ToastService.ShowError(L("Nothing was saved: every stage needs an inner name of its own.", "Chưa lưu: mỗi giai đoạn cần một tên nội bộ riêng."));
            return;
        }

        this._isSaving = true;
        try
        {
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(SeasonPlanPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<SeasonPlanConfiguration>(this.PersistenceContextProvider, typeof(SeasonPlanPlugIn), default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(L("Saved Season Plan.", "Đã lưu Lộ trình mùa giải."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Season Plan.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
