// <copyright file="QolSettings.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for <see cref="QolPlugIn"/> (<c>/qol-settings</c>).
/// </summary>
public partial class QolSettings : ComponentBase
{
    private QolConfiguration? _configuration;
    private QolState _state = new();
    private string _allowedMapsText = "0, 2, 3";
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private string? _statusMessage;
    private bool _statusIsError;
    private MiningRewardEntry? _new;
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
    private ILogger<QolSettings> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override async Task OnInitializedAsync() => await this.LoadAsync().ConfigureAwait(true);

    private string L(string en, string vi) => IsVi ? vi : en;

    // The game needs both values, so the page has one switch for them.
    private bool IsOn => this._isActive && this._configuration?.Enabled is true;

    private IReadOnlyList<(int Group, int Number)> Maps => this._allowedMapsText
        .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(text => short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : (short?)null)
        .OfType<short>()
        .Select(number => (0, (int)number))
        .ToList();

    private static void ChooseItem(MiningRewardEntry reward, GameObjectChoice choice)
    {
        (reward.ItemGroup, reward.ItemNumber) = (choice.Group, (short)choice.Number);
        reward.NameEn = choice.Name.ValueInNeutralLanguage;
        reward.NameVi = choice.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) is { Length: > 0 } name ? name : reward.NameEn;
    }

    private void SwitchOn(bool isOn)
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        configuration.Enabled = isOn;
        this._isActive |= isOn;
    }

    private void SetMaps(IEnumerable<(int Group, int Number)> maps) =>
        this._allowedMapsText = string.Join(", ", maps.Select(map => map.Number).Distinct());

    private void AddReward(GameObjectChoice choice)
    {
        var reward = new MiningRewardEntry { Weight = 1 };
        ChooseItem(reward, choice);
        this._new = reward;
        this._configuration?.MiningRewards.Add(reward);
    }

    private string Summary(QolConfiguration c)
    {
        var commands = new List<string>();
        if (c.RequestsToggleEnabled)
        {
            commands.Add("/requests");
        }

        if (c.ServerInfoEnabled)
        {
            commands.Add("/srvinfo");
        }

        if (c.MiningEnabled)
        {
            commands.Add("/mine");
        }

        return commands.Count == 0
            ? this.L("None of the commands is on.", "Không có lệnh nào được bật.")
            : string.Format(this.L("Players can write {0}.", "Người chơi có thể gõ {0}."), EventText.And(commands));
    }

    private string MiningSummary(QolConfiguration c)
    {
        var maps = this.Maps.Select(map => this._words.Name(GamePictureKind.Map, 0, map.Number)).ToList();
        var text = string.Format(
            maps.Count == 0 ? this.L("A player can dig every {0} seconds on every map.", "Người chơi có thể đào mỗi {0} giây ở mọi bản đồ.") : this.L("A player can dig every {0} seconds on {1}.", "Người chơi có thể đào mỗi {0} giây ở {1}."),
            c.MiningCooldownSeconds,
            EventText.Or(maps));
        if (c.MiningRequiredItemGroup >= 0)
        {
            text += " " + string.Format(this.L("The bag must hold {0}.", "Trong túi phải có {0}."), this._words.Name(GamePictureKind.Item, c.MiningRequiredItemGroup, c.MiningRequiredItemNumber));
        }

        return this.IsOn ? text : text + " " + this.L("It works only while the main switch above is on.", "Chỉ hoạt động khi công tắc chính ở trên đang bật.");
    }

    private string RewardSentence(QolConfiguration c, MiningRewardEntry reward)
    {
        var all = c.MiningRewards.Sum(r => (long)Math.Max(0, r.Weight));
        var what = EventText.Reward(0, CashShopCoinType.WCoinC, reward.Zen, reward.ItemGroup < 0 ? null : this._words.Name(GamePictureKind.Item, reward.ItemGroup, reward.ItemNumber));
        return string.Format(
            this.L("{0:0.##} of 100 tries: {1}", "{0:0.##} trong 100 lần: {1}"),
            all == 0 ? 0 : Math.Max(0, reward.Weight) * 100.0 / all,
            what.Length == 0 ? this.L("nothing", "không có gì") : what);
    }

    private void ReloadState()
    {
        var path = string.IsNullOrWhiteSpace(this._configuration?.FileName)
            ? new QolConfiguration().FileName
            : this._configuration.FileName;
        this._state = QolStore.Open(path).Snapshot();
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<QolConfiguration>(
                this.PersistenceContextProvider,
                typeof(QolPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            this._words = new GameWords(await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true));
            var cfg = saved ?? new QolConfiguration();
            this._configuration = JsonSerializer.Deserialize<QolConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new QolConfiguration();
            this._allowedMapsText = string.Join(", ", this._configuration.MiningAllowedMapNumbers);
            this.ReloadState();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading QolSettings configuration.");
            this._statusIsError = true;
            this._statusMessage = ex.Message;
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
        this._statusMessage = null;
        this._statusIsError = false;
        try
        {
            cfg.MiningCooldownSeconds = Math.Clamp(cfg.MiningCooldownSeconds, 1, 3600);
            cfg.MiningAllowedMapNumbers = this._allowedMapsText
                .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => short.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) ? (short?)num : null)
                .Where(n => n.HasValue)
                .Select(n => n!.Value)
                .Distinct()
                .ToList();

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(QolPlugIn).GUID;

            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<QolConfiguration>(
                this.PersistenceContextProvider,
                typeof(QolPlugIn),
                default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this._statusMessage = this.L("QoL settings saved.", "Đã lưu cài đặt QoL.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving QolSettings configuration.");
            this._statusIsError = true;
            this._statusMessage = ex.Message;
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
