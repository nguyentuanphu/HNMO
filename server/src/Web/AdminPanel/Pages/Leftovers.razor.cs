// <copyright file="Leftovers.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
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
/// Admin configuration and recent activity log page for <see cref="CombiningLeftoversPlugIn"/>.
/// </summary>
public partial class Leftovers : ComponentBase
{
    private static readonly TimeZoneInfo SydneyZone = ResolveSydneyZone();
    private CombiningLeftoversConfiguration? _configuration;
    private IReadOnlyList<LeftoversLogEntry> _logs = [];
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private int _seasonCap;
    private object? _new;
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
    private ILogger<Leftovers> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string SydneyTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SydneyZone)
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static TimeZoneInfo ResolveSydneyZone() => HNMO.Interfaces.HostSettings.CurrentTimeZone();

    private static string ActionCaption(string action) => action switch
    {
        "Combine" => L("Combined", "Ghép thành công"),
        "CombineFail" => L("Failed", "Ghép thất bại"),
        "Exchange" => L("Exchanged", "Đã đổi"),
        _ => action,
    };

    private static string ViName(GameObjectChoice choice) =>
        choice.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) is { Length: > 0 } name ? name : choice.Name.ValueInNeutralLanguage;

    private static void ChooseInput(LeftoverIngredient input, GameObjectChoice choice)
    {
        (input.Group, input.Number, input.ExactLevel) = ((byte)choice.Group, (short)choice.Number, -1);
        (input.NameEn, input.NameVi) = (choice.Name.ValueInNeutralLanguage, ViName(choice));
    }

    private static void AddInput(LeftoverRecipe recipe, GameObjectChoice choice)
    {
        var input = new LeftoverIngredient();
        ChooseInput(input, choice);
        recipe.Inputs.Add(input);
    }

    // Players read the name of an ingredient, so a box gets the name of its level.
    private static void ChooseLevel(LeftoverIngredient input, int level)
    {
        input.ExactLevel = level;
        if (GameWords.NamesAtLevel(input.Group, input.Number, level) is { } names)
        {
            (input.NameEn, input.NameVi) = names;
        }
    }

    private static string FreeId(string prefix, IEnumerable<string> ids)
    {
        var used = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var number = used.Count + 1;
        while (used.Contains($"{prefix}-{number}"))
        {
            number++;
        }

        return $"{prefix}-{number}";
    }

    private string Summary(CombiningLeftoversConfiguration c)
    {
        var admin = Math.Max(1, c.MaxBoxLevel);
        var opens = c.ExchangeNpcNumber > 0
            ? string.Format(L("Players press F10 or click {0}.", "Người chơi bấm F10 hoặc bấm vào {0}."), this._words.Name(GamePictureKind.Npc, 0, c.ExchangeNpcNumber))
            : L("Players press F10.", "Người chơi bấm F10.");
        var boxes = this._seasonCap > 0 && this._seasonCap < admin
            ? string.Format(L("They can make boxes up to +{0} now, because the Season Plan allows no more; your own limit is +{1}.", "Hiện ghép được hộp tới +{0} vì Lộ trình mùa giải chưa cho cao hơn; giới hạn của bạn là +{1}."), this._seasonCap, admin)
            : string.Format(L("They can make boxes up to +{0}.", "Có thể ghép hộp tới +{0}."), admin);
        return $"{opens} {boxes}";
    }

    private string RecipeSentence(LeftoverRecipe recipe)
    {
        var gives = recipe.Inputs.Select(input => $"{input.Count} × {this._words.ItemWithLevel(input.Group, input.Number, input.ExactLevel)}").ToList();
        if (recipe.ZenCost > 0)
        {
            gives.Add($"{EventText.Amount(recipe.ZenCost)} Zen");
        }

        return string.Format(
            L("{0} become {1} ({2}% chance)", "{0} thành {1} (tỷ lệ {2}%)"),
            gives.Count == 0 ? L("Nothing", "Không gì cả") : EventText.And(gives),
            this._words.ItemWithLevel(recipe.OutputGroup, recipe.OutputNumber, recipe.OutputLevel),
            recipe.SuccessRatePercent);
    }

    private string OfferSentence(LeftoverExchangeOffer offer)
    {
        var item = offer.RewardItemCount > 0 ? this._words.ItemWithLevel(offer.RewardGroup, offer.RewardNumber, offer.RewardLevel) : null;
        var reward = EventText.Reward(offer.RewardCoins, offer.RewardCoinType, offer.RewardZen, item, offer.RewardItemCount);
        return string.Format(
            L("{0} × {1} give {2}", "{0} × {1} đổi được {2}"),
            offer.InputCount,
            this._words.ItemWithLevel(offer.InputGroup, offer.InputNumber, offer.InputLevel),
            reward.Length == 0 ? L("nothing yet", "chưa có gì") : reward);
    }

    private void AddRecipe(GameObjectChoice choice)
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        var recipe = new LeftoverRecipe
        {
            Id = FreeId("recipe", configuration.Recipes.Select(r => r.Id)),
            NameEn = choice.Name.ValueInNeutralLanguage,
            NameVi = ViName(choice),
            OutputGroup = (byte)choice.Group,
            OutputNumber = (short)choice.Number,
        };
        this._new = recipe;
        configuration.Recipes.Add(recipe);
    }

    private void AddOffer(GameObjectChoice choice)
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        var offer = new LeftoverExchangeOffer
        {
            Id = FreeId("offer", configuration.ExchangeOffers.Select(o => o.Id)),
            NameEn = choice.Name.ValueInNeutralLanguage,
            NameVi = ViName(choice),
            InputGroup = (byte)choice.Group,
            InputNumber = (short)choice.Number,
        };
        this._new = offer;
        configuration.ExchangeOffers.Add(offer);
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<CombiningLeftoversConfiguration>(
                this.PersistenceContextProvider,
                typeof(CombiningLeftoversPlugIn),
                default).ConfigureAwait(true);

            this._isActive = isActive;
            this._words = new GameWords(await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true));
            var cfg = saved ?? new CombiningLeftoversConfiguration();
            cfg = JsonSerializer.Deserialize<CombiningLeftoversConfiguration>(JsonSerializer.Serialize(cfg)) ?? new CombiningLeftoversConfiguration();
            this._configuration = cfg;

            var seasonConfiguration = await PlugInSettings.ReadActiveAsync<HNMO.GameLogic.PlugIns.SeasonPlan.SeasonPlanConfiguration>(
                this.PersistenceContextProvider,
                typeof(HNMO.GameLogic.PlugIns.SeasonPlan.SeasonPlanPlugIn),
                default).ConfigureAwait(true);
            this._seasonCap = HNMO.GameLogic.PlugIns.SeasonPlan.SeasonPlanEngine.CapFor(seasonConfiguration, DateTime.UtcNow);

            var store = CombiningLeftoversStore.Open(cfg.FileName);
            this._logs = store.RecentLogs(25);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Combining Leftovers.");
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

        cfg.Recipes = cfg.Recipes.Where(r => !string.IsNullOrWhiteSpace(r.Id)).ToList();
        cfg.ExchangeOffers = cfg.ExchangeOffers.Where(o => !string.IsNullOrWhiteSpace(o.Id)).ToList();

        this._isSaving = true;
        try
        {
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(CombiningLeftoversPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<CombiningLeftoversConfiguration>(this.PersistenceContextProvider, typeof(CombiningLeftoversPlugIn), default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(L("Saved Combining Leftovers.", "Đã lưu Đổi đồ dư."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Combining Leftovers.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
