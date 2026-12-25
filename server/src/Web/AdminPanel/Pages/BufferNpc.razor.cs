// <copyright file="BufferNpc.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.BufferNpc;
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
/// Admin configuration page for <see cref="BufferNpcPlugIn"/>.
/// </summary>
public partial class BufferNpc : ComponentBase
{
    private BufferNpcConfiguration? _configuration;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private GameWords _words = new(null);
    private IReadOnlyList<(short Number, string Name)> _effects = [];

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<BufferNpc> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) => IsVi ? vi : en;

    private static bool IsExtra(short effect) => BufferNpcConfiguration.Presets.All(preset => preset.EffectNumber != effect);

    private static void Change(List<short> numbers, int number, bool isAdded)
    {
        if (!isAdded)
        {
            numbers.Remove((short)number);
        }
        else if (!numbers.Contains((short)number))
        {
            numbers.Add((short)number);
        }
    }

    private static string Duration(int seconds) => seconds switch
    {
        0 => L("for their normal time", "trong thời gian bình thường của bùa"),
        _ when seconds % 3600 == 0 => string.Format(L("for {0} hour(s)", "trong {0} giờ"), seconds / 3600),
        _ when seconds % 60 == 0 => string.Format(L("for {0} minute(s)", "trong {0} phút"), seconds / 60),
        _ => string.Format(L("for {0} seconds", "trong {0} giây"), seconds),
    };

    private bool IsKnown(short effect) => this._effects.Any(known => known.Number == effect);

    private string EffectName(short effect) =>
        this._effects.FirstOrDefault(known => known.Number == effect).Name ?? L("Unknown in this season", "Không có trong mùa này");

    private void AddEffect(string? number)
    {
        if (short.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var effect) && this._configuration is { } cfg)
        {
            Change(cfg.BuffEffectNumbers, effect, true);
        }
    }

    private string Summary(BufferNpcConfiguration cfg)
    {
        if (cfg.NpcNumbers.Count == 0)
        {
            return L("No NPC is chosen: when you save, the Elf Soldier is taken.", "Chưa chọn NPC: khi lưu sẽ dùng Elf Soldier.");
        }

        if (cfg.BuffEffectNumbers.Count == 0)
        {
            return L("No blessing is chosen yet, so players get nothing.", "Chưa chọn bùa nào nên người chơi không nhận được gì.");
        }

        var npcs = EventText.Or(cfg.NpcNumbers.Select(number => this._words.Name(GamePictureKind.Npc, 0, number)).ToList());
        var who = cfg.MaxResets < 0
            ? string.Format(L("up to level {0}", "đến cấp {0}"), cfg.MaxLevel)
            : string.Format(L("up to level {0} with at most {1} reset(s)", "đến cấp {0} và tối đa {1} lần reset"), cfg.MaxLevel, cfg.MaxResets);
        var price = cfg.ZenCost > 0 ? string.Format(L("for {0} Zen", "với giá {0} Zen"), EventText.Amount(cfg.ZenCost)) : L("free of charge", "miễn phí");
        return string.Format(L("Characters {0} who click on {1} get {2} blessing(s) {3}, {4}.", "Nhân vật {0} bấm vào {1} sẽ nhận {2} bùa {3}, {4}."), who, npcs, cfg.BuffEffectNumbers.Count, Duration(cfg.DurationSeconds), price);
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<BufferNpcConfiguration>(
                this.PersistenceContextProvider,
                typeof(BufferNpcPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            var cfg = saved ?? new BufferNpcConfiguration();
            cfg = JsonSerializer.Deserialize<BufferNpcConfiguration>(JsonSerializer.Serialize(cfg)) ?? new BufferNpcConfiguration();
            this._configuration = cfg;

            cfg.NpcNumbers ??= [];
            cfg.BuffEffectNumbers ??= [];

            // The game takes only effects which change a value of the character.
            var game = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
            this._words = new GameWords(game);
            this._effects = game.MagicEffects
                .Where(effect => effect.PowerUpDefinitions.Any(powerUp => powerUp.Boost is not null && powerUp.TargetAttribute is not null))
                .GroupBy(effect => effect.Number)
                .Select(effects => (effects.Key, Name: effects.First().Name.ToString() ?? string.Empty))
                .OrderBy(effect => effect.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Buffer NPC configuration.");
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
            cfg.MaxLevel = Math.Clamp(cfg.MaxLevel, 1, 1000);
            cfg.MaxResets = Math.Clamp(cfg.MaxResets, -1, 10000);
            cfg.DurationSeconds = Math.Clamp(cfg.DurationSeconds, 0, 86400);
            cfg.ZenCost = Math.Max(0, cfg.ZenCost);

            if (cfg.NpcNumbers.Count == 0)
            {
                cfg.NpcNumbers.Add(257);
            }

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(BufferNpcPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<BufferNpcConfiguration>(this.PersistenceContextProvider, typeof(BufferNpcPlugIn), default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(L("Saved Buffer NPC settings.", "Đã lưu cài đặt NPC Buffer."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Buffer NPC settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
