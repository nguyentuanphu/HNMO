// <copyright file="Marriage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Marriage;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin page for <see cref="MarriagePlugIn"/> (<c>/marriage</c>).
/// </summary>
public partial class Marriage
{
    private MarriageConfiguration _configuration = new();
    private IReadOnlyList<MarriageCoupleEntry> _couples = [];
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _isActive;
    private GameWords _words = new(null);

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<Marriage> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await this.LoadAsync().ConfigureAwait(true);
    }

    private static string L(string english, string vietnamese) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? vietnamese : english;

    private static string FormatSydney(DateTime utc)
    {
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), HNMO.Interfaces.HostSettings.CurrentTimeZone())
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentUICulture);
    }

    private static string TitleHint => L("The game puts the name of the husband or wife where {spouse} stands.", "Trò chơi thay {spouse} bằng tên của vợ hoặc chồng.");

    private static string BonusSummary(MarriageConfiguration c)
    {
        var bonus = new List<string>();
        if (c.CoupleExpBonusPercent > 0)
        {
            bonus.Add(string.Format(L("{0}% more EXP", "thêm {0}% EXP"), c.CoupleExpBonusPercent));
        }

        if (c.CoupleDefenseBonus > 0)
        {
            bonus.Add(string.Format(L("{0} defense", "{0} phòng thủ"), c.CoupleDefenseBonus));
        }

        return bonus.Count == 0
            ? L("A couple which hunts in one party gets nothing extra.", "Cặp đôi đi săn chung tổ đội không được thêm gì.")
            : string.Format(L("A couple which hunts in one party gets {0}.", "Cặp đôi đi săn chung tổ đội được {0}."), EventText.And(bonus));
    }

    private static string DivorceSummary(MarriageConfiguration c) =>
        string.Format(
            L("A divorce {0}. {1}", "Ly hôn {0}. {1}"),
            c.DivorceZenFee > 0 ? string.Format(L("costs {0} Zen", "tốn {0} Zen"), EventText.Amount(c.DivorceZenFee)) : L("is free", "miễn phí"),
            c.RemarryCooldownHours > 0
                ? string.Format(L("After it a player waits {0} hour(s) before marrying again.", "Sau đó phải chờ {0} giờ mới được kết hôn lại."), c.RemarryCooldownHours)
                : L("A player can marry again at once.", "Có thể kết hôn lại ngay."));

    private string WeddingSummary(MarriageConfiguration c) =>
        string.Format(
            L("Two players from level {0} can marry{1}. {2}", "Hai người chơi từ cấp {0} có thể kết hôn{1}. {2}"),
            c.MinimumLevel,
            c.RequireCeremonyLocation ? string.Format(L(" in {0} near {1}, {2}", " tại {0}, gần tọa độ {1}, {2}"), this._words.Name(GamePictureKind.Map, 0, c.CeremonyMapNumber), c.CeremonyX, c.CeremonyY) : L(" anywhere", " ở bất kỳ đâu"),
            c.CeremonyZenCost > 0 ? string.Format(L("The wedding costs {0} Zen.", "Lễ cưới tốn {0} Zen."), EventText.Amount(c.CeremonyZenCost)) : L("The wedding is free.", "Lễ cưới miễn phí."));

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<MarriageConfiguration>(
                this.PersistenceContextProvider,
                typeof(MarriagePlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            this._words = new GameWords(await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true));
            var cfg = saved ?? new MarriageConfiguration();
            this._configuration = JsonSerializer.Deserialize<MarriageConfiguration>(JsonSerializer.Serialize(cfg)) ?? new MarriageConfiguration();
            this._couples = new MarriageEngine(this._configuration, MarriageStore.Open(this._configuration.FileName), isActive).AllCouples();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Marriage configuration.");
            this.ToastService.ShowError(string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        this._configuration.MinimumLevel = Math.Clamp(this._configuration.MinimumLevel, 1, 400);
        this._configuration.CeremonyRadius = Math.Clamp(this._configuration.CeremonyRadius, 2, 60);
        this._isSaving = true;
        try
        {
            var holder = new PlugInConfiguration();
            holder.SetConfiguration(this._configuration, null);
            var json = holder.CustomConfiguration ?? "{}";
            var id = typeof(MarriagePlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, this._configuration, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, this._configuration, json, true, token, default).ConfigureAwait(true);
            }

            var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
            if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
            {
                await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
            }

            this.ToastService.ShowSuccess(L("Saved Marriage settings.", "Đã lưu cài đặt Kết hôn."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Marriage settings.");
            this.ToastService.ShowError(string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private void DissolveCouple(string partnerAName)
    {
        var engine = new MarriageEngine(this._configuration, MarriageStore.Open(this._configuration.FileName), true);
        if (engine.Divorce(partnerAName, DateTime.UtcNow, out _) == MarriageActionResult.Success)
        {
            this._couples = engine.AllCouples();
            this.ToastService.ShowSuccess(L("Dissolved marriage.", "Đã hủy kết hôn."));
        }
    }
}
