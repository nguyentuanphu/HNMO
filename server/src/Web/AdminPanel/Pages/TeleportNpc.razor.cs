// <copyright file="TeleportNpc.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.TeleportNpc;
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
/// Admin configuration page for <see cref="TeleportNpcPlugIn"/>.
/// </summary>
public partial class TeleportNpc : ComponentBase
{
    private TeleportNpcConfiguration? _configuration;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private string _npcNumbersText = "247, 540";
    private TeleportDestinationConfig? _new;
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
    private ILogger<TeleportNpc> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private bool _loadStarted;

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        this._isLoading = true;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !this._loadStarted)
        {
            this._loadStarted = true;
            _ = this.LoadInBackgroundAsync();
        }

        return Task.CompletedTask;
    }

    private async Task LoadInBackgroundAsync()
    {
        try
        {
            await this.LoadAsync().ConfigureAwait(true);
        }
        finally
        {
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    private static List<short> ParseNpcNumbers(string raw)
    {
        var list = new List<short>();
        foreach (var part in (raw ?? string.Empty).Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (short.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) && num > 0 && !list.Contains(num))
            {
                list.Add(num);
            }
        }

        return list;
    }

    private static string L(string en, string vi) => IsVi ? vi : en;

    private static string Rules(TeleportDestinationConfig dest)
    {
        var rules = new List<string>
        {
            dest.ZenCost > 0 ? $"{EventText.Amount(dest.ZenCost)} Zen" : L("Free", "Miễn phí"),
            dest.MaxLevel > 0
                ? string.Format(L("level {0} to {1}", "cấp {0} đến {1}"), dest.MinLevel, dest.MaxLevel)
                : string.Format(L("from level {0}", "từ cấp {0}"), dest.MinLevel),
        };
        if (dest.MinResets > 0)
        {
            rules.Add(string.Format(L("{0} reset(s)", "{0} lần reset"), dest.MinResets));
        }

        if (dest.VipOnly)
        {
            rules.Add(L("only VIP", "chỉ VIP"));
        }

        if (!dest.AllowPk)
        {
            rules.Add(L("no player killers", "không cho PK"));
        }

        return string.Join(" · ", rules);
    }

    private string Summary(TeleportNpcConfiguration cfg)
    {
        var npcs = ParseNpcNumbers(this._npcNumbersText).Select(number => this._words.Name(GamePictureKind.Npc, 0, number)).ToList();
        return npcs.Count == 0
            ? L("No NPC opens the list yet: add one.", "Chưa có NPC nào mở danh sách: hãy thêm một NPC.")
            : string.Format(L("A click on {0} shows {1} place(s).", "Bấm vào {0} sẽ hiện {1} điểm đến."), EventText.Or(npcs), cfg.Destinations.Count(dest => dest.Enabled));
    }

    private void ChangeNpc(int number, bool isAdded)
    {
        var numbers = ParseNpcNumbers(this._npcNumbersText);
        numbers.Remove((short)number);
        if (isAdded)
        {
            numbers.Add((short)number);
        }

        this._npcNumbersText = string.Join(", ", numbers);
    }

    private void AddDestination(GameObjectChoice map)
    {
        if (this._configuration is null)
        {
            return;
        }

        var next = this._configuration.Destinations.Count + 1;
        while (this._configuration.Destinations.Any(d => string.Equals(d.Id, $"dest_{next}", StringComparison.OrdinalIgnoreCase)))
        {
            next++;
        }

        var nameEn = map.Name.ValueInNeutralLanguage;
        this._new = new TeleportDestinationConfig
        {
            Id = $"dest_{next}",
            Enabled = true,
            NameEn = nameEn,
            NameVi = map.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) is { Length: > 0 } name ? name : nameEn,
            MapNumber = (short)map.Number,
            TargetX = 130,
            TargetY = 127,
            MinLevel = 1,
            ZenCost = 1000,
        };
        this._configuration.Destinations.Add(this._new);
    }

    private void RemoveDestination(int index)
    {
        if (this._configuration is null || index < 0 || index >= this._configuration.Destinations.Count)
        {
            return;
        }

        this._configuration.Destinations.RemoveAt(index);
    }

    private void RestoreDefaults()
    {
        if (this._configuration is null)
        {
            return;
        }

        this._configuration.Destinations = TeleportNpcConfiguration.CreateDefaultDestinations();
        this.ToastService.ShowSuccess(L("Restored starter destinations (click Save to apply).", "Đã khôi phục danh sách mẫu (bấm Lưu để áp dụng)."));
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<TeleportNpcConfiguration>(
                this.PersistenceContextProvider,
                typeof(TeleportNpcPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            this._words = new GameWords(await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true));
            var cfg = saved ?? new TeleportNpcConfiguration();
            this._configuration = JsonSerializer.Deserialize<TeleportNpcConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new TeleportNpcConfiguration();
            this._npcNumbersText = string.Join(", ", this._configuration.NpcNumbers ?? []);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Teleport NPC configuration.");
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
        try
        {
            cfg.Enabled = this._isActive;
            cfg.NpcNumbers = ParseNpcNumbers(this._npcNumbersText);
            foreach (var d in cfg.Destinations)
            {
                d.Id = (d.Id ?? string.Empty).Trim();
                d.NameEn = (d.NameEn ?? string.Empty).Trim();
                d.NameVi = (d.NameVi ?? string.Empty).Trim();
                d.MinLevel = Math.Max(0, d.MinLevel);
                d.MaxLevel = Math.Max(0, d.MaxLevel);
                d.MinResets = Math.Max(0, d.MinResets);
                d.ZenCost = Math.Max(0, d.ZenCost);
            }

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(TeleportNpcPlugIn).GUID;

            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<TeleportNpcConfiguration>(
                this.PersistenceContextProvider,
                typeof(TeleportNpcPlugIn),
                default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(L("Teleport NPC settings saved.", "Đã lưu cài đặt NPC Dịch Chuyển."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Teleport NPC settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
