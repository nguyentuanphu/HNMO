// <copyright file="Talismans.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Talismans;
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
/// Admin configuration page for <see cref="TalismanPlugIn"/> (bag talismans/figurines and capped stat-point consumables).
/// </summary>
public partial class Talismans : ComponentBase
{
    private TalismanConfiguration? _configuration;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private object? _new;
    private GameWords _words = new(null);
    private List<(short Number, string Name)> _effects = [];

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<Talismans> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) => IsVi ? vi : en;

    private static string ViName(GameObjectChoice choice) =>
        choice.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) is { Length: > 0 } name ? name : choice.Name.ValueInNeutralLanguage;

    private static void ChooseItem(TalismanDefinitionConfig talisman, GameObjectChoice choice)
    {
        (talisman.ItemGroup, talisman.ItemNumber) = ((byte)choice.Group, (short)choice.Number);
        (talisman.NameEn, talisman.NameVi) = (choice.Name.ValueInNeutralLanguage, ViName(choice));
    }

    private static void ChooseItem(StatConsumableDefinitionConfig scroll, GameObjectChoice choice)
    {
        (scroll.ItemGroup, scroll.ItemNumber) = ((byte)choice.Group, (short)choice.Number);
        (scroll.NameEn, scroll.NameVi) = (choice.Name.ValueInNeutralLanguage, ViName(choice));
    }

    private static IEnumerable<(string Bucket, string Name)> Buckets() =>
    [
        ("levelUpPoints", L("Free points, the player decides", "Điểm tự do, người chơi tự cộng")),
        ("str", L("Strength", "Sức mạnh")),
        ("agi", L("Agility", "Nhanh nhẹn")),
        ("vit", L("Vitality", "Thể lực")),
        ("ene", L("Energy", "Năng lượng")),
        ("cmd", L("Command", "Mệnh lệnh")),
    ];

    private static string ScrollSentence(StatConsumableDefinitionConfig scroll)
    {
        var bucket = TalismanEngine.NormalizeBucket(scroll.TargetBucket);
        return bucket == "levelUpPoints"
            ? string.Format(L("{0} gives {1} free stat points", "{0} cho {1} điểm tự do"), L(scroll.NameEn, scroll.NameVi), scroll.PointsPerUse)
            : string.Format(L("{0} gives {1} points of {2}", "{0} cho {1} điểm {2}"), L(scroll.NameEn, scroll.NameVi), scroll.PointsPerUse, Buckets().First(entry => entry.Bucket == bucket).Name);
    }

    private string TalismanSentence(TalismanDefinitionConfig talisman)
    {
        var gives = new List<string>();
        void Add(double amount, string text)
        {
            if (amount > 0)
            {
                gives.Add(string.Format(CultureInfo.CurrentCulture, text, amount));
            }
        }

        Add(talisman.BonusExpPercent, L("{0:0.##}% more EXP", "thêm {0:0.##}% EXP"));
        Add(talisman.BonusZenPercent, L("{0:0.##}% more Zen", "thêm {0:0.##}% Zen"));
        Add(talisman.BonusDamage, L("{0:N0} damage", "{0:N0} sát thương"));
        Add(talisman.BonusDefense, L("{0:N0} defense", "{0:N0} phòng thủ"));
        Add(talisman.BonusMaxHp, L("{0:N0} health", "{0:N0} máu"));
        Add(talisman.BonusAttackSpeed, L("{0:N0} attack speed", "{0:N0} tốc độ đánh"));
        Add(talisman.CriticalChancePercent, L("{0:0.##}% critical chance", "{0:0.##}% chí mạng"));
        if (talisman.GrantedMagicEffectNumber is > 0 and var number)
        {
            var buff = this._effects.FirstOrDefault(effect => effect.Number == number).Name;
            gives.Add(string.Format(L("the buff {0}", "hiệu ứng {0}"), buff ?? L("which this season doesn't have", "không có trong mùa này")));
        }

        var name = L(talisman.NameEn, talisman.NameVi);
        return gives.Count == 0
            ? string.Format(L("{0} gives nothing yet", "{0} chưa có tác dụng gì"), name)
            : string.Format(L("{0} gives {1}", "{0} cho {1}"), name, EventText.And(gives));
    }

    private string TalismanDetail(TalismanDefinitionConfig talisman)
    {
        var item = this._words.Name(GamePictureKind.Item, talisman.ItemGroup, talisman.ItemNumber) + (talisman.MinItemLevel is > 0 and var level ? $" +{level}" : string.Empty);
        return string.Format(L("Item: {0}. ", "Vật phẩm: {0}. "), item) + (talisman.StackCopies
            ? string.Format(L("Up to {0} of them count.", "Tối đa tính {0} cái."), talisman.MaxStacks)
            : L("A second one gives nothing more.", "Mang thêm cái thứ hai không tăng nữa."));
    }

    private void AddTalisman(GameObjectChoice choice)
    {
        var talisman = new TalismanDefinitionConfig { BonusDamage = 15, BonusDefense = 15 };
        ChooseItem(talisman, choice);
        this._new = talisman;
        this._configuration?.Talismans.Add(talisman);
    }

    private void RemoveTalisman(int index)
    {
        if (this._configuration is not null && index >= 0 && index < this._configuration.Talismans.Count)
        {
            this._configuration.Talismans.RemoveAt(index);
        }
    }

    private void AddConsumable(GameObjectChoice choice)
    {
        var scroll = new StatConsumableDefinitionConfig();
        ChooseItem(scroll, choice);
        this._new = scroll;
        this._configuration?.StatConsumables.Add(scroll);
    }

    private void RemoveConsumable(int index)
    {
        if (this._configuration is not null && index >= 0 && index < this._configuration.StatConsumables.Count)
        {
            this._configuration.StatConsumables.RemoveAt(index);
        }
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<TalismanConfiguration>(
                this.PersistenceContextProvider,
                typeof(TalismanPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            var game = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
            this._words = new GameWords(game);
            this._effects = EffectField.EffectsOf(game);
            var cfg = saved ?? new TalismanConfiguration();
            this._configuration = JsonSerializer.Deserialize<TalismanConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new TalismanConfiguration();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Talismans configuration.");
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
            cfg.GlobalStatPointsCap = Math.Clamp(cfg.GlobalStatPointsCap, 1, 1_000_000);
            foreach (var t in cfg.Talismans)
            {
                t.MaxStacks = Math.Clamp(t.MaxStacks, 1, 64);
                t.BonusExpPercent = Math.Max(0, t.BonusExpPercent);
                t.BonusZenPercent = Math.Max(0, t.BonusZenPercent);
                t.BonusDamage = Math.Max(0, t.BonusDamage);
                t.BonusDefense = Math.Max(0, t.BonusDefense);
                t.BonusMaxHp = Math.Max(0, t.BonusMaxHp);
                t.BonusAttackSpeed = Math.Max(0, t.BonusAttackSpeed);
                t.CriticalChancePercent = Math.Max(0, t.CriticalChancePercent);
            }

            foreach (var c in cfg.StatConsumables)
            {
                c.PointsPerUse = Math.Clamp(c.PointsPerUse, 1, 10000);
                c.TargetBucket = TalismanEngine.NormalizeBucket(c.TargetBucket);
            }

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(TalismanPlugIn).GUID;

            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<TalismanConfiguration>(
                this.PersistenceContextProvider,
                typeof(TalismanPlugIn),
                default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(L("Saved Talismans & Stat Consumables settings.", "Đã lưu cài đặt Bùa Hộ Thân & Vật Phẩm Cộng Điểm."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Talismans settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
