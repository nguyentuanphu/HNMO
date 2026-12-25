// <copyright file="FixedOptions.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for <see cref="FixedItemOptionsPlugIn"/>.
/// </summary>
public partial class FixedOptions : ComponentBase
{
    private FixedItemOptionsConfiguration? _configuration;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private int _saves;
    private FixedItemOptionRule? _new;
    private GameConfiguration? _gameConfiguration;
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
    private ILogger<FixedOptions> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) => IsVi ? vi : en;

    private static string OptionStep(int level) => string.Format(L("Step {0}", "Bậc {0}"), level);

    private static string KindOf(FixedItemOptionRule rule) => (rule.ItemGroup, rule.ItemNumber) switch
    {
        ( < 0, < 0) => "all",
        ( < 0, _) => "number",
        (_, < 0) => rule.ItemGroup.ToString(CultureInfo.InvariantCulture),
        _ => "one",
    };

    private static void ChooseKind(FixedItemOptionRule rule, ChangeEventArgs args)
    {
        var kind = args.Value?.ToString();
        if (kind == "all")
        {
            (rule.ItemGroup, rule.ItemNumber) = (-1, -1);
        }
        else if (kind == "one")
        {
            (rule.ItemGroup, rule.ItemNumber) = (Math.Max(0, rule.ItemGroup), Math.Max(0, rule.ItemNumber));
        }
        else if (int.TryParse(kind, NumberStyles.Integer, CultureInfo.InvariantCulture, out var group))
        {
            (rule.ItemGroup, rule.ItemNumber) = (group, -1);
        }
    }

    private IEnumerable<ItemDefinition> ItemsOf(FixedItemOptionRule rule) =>
        (this._gameConfiguration?.Items ?? []).Where(item => (rule.ItemGroup < 0 || item.Group == rule.ItemGroup) && (rule.ItemNumber < 0 || item.Number == rule.ItemNumber));

    private string RuleSentence(FixedItemOptionRule rule)
    {
        var items = KindOf(rule) switch
        {
            "all" => L("Every item", "Mọi vật phẩm"),
            "number" => string.Format(L("Every item with the number {0}", "Mọi vật phẩm mang số {0}"), rule.ItemNumber),
            "one" => this._words.Name(GamePictureKind.Item, rule.ItemGroup, rule.ItemNumber),
            _ => string.Format(L("All: {0}", "Tất cả: {0}"), LookupNumberField.CategoryName(rule.ItemGroup)),
        };
        var source = FixedItemOptionsEngine.NormalizeSourceFilter(rule.SourceFilter) switch
        {
            "drop" => L(" from monsters", " từ quái"),
            "box_event" => L(" from boxes and events", " từ hộp và sự kiện"),
            _ => string.Empty,
        };
        var map = rule.MapNumber < 0 ? string.Empty : string.Format(L(" in {0}", " ở {0}"), this._words.Name(GamePictureKind.Map, 0, rule.MapNumber));
        var has = new List<string>();
        if (rule.PinLuck)
        {
            has.Add(L("luck", "may mắn"));
        }

        if (rule.PinSkill)
        {
            has.Add(L("their skill", "kỹ năng"));
        }

        if (rule.MinLevel > 0)
        {
            has.Add(string.Format(L("at least level +{0}", "ít nhất cấp +{0}"), rule.MinLevel));
        }

        if (rule.MinOptionLevel > 0)
        {
            has.Add(string.Format(L("at least additional option step {0}", "tùy chọn cộng thêm ít nhất bậc {0}"), rule.MinOptionLevel));
        }

        if (rule.MinExcellentCount > 0)
        {
            has.Add(string.Format(L("at least {0} excellent option(s)", "ít nhất {0} dòng hoàn hảo"), rule.MinExcellentCount));
        }

        has.AddRange(ExcellentField.Of(this.ItemsOf(rule), rule.ForcedExcellentBits).Where(option => (rule.ForcedExcellentBits & option.Bit) != 0).Select(option => option.Name));
        return $"{items}{source}{map}: " + (has.Count == 0 ? L("nothing is fixed yet", "chưa cố định gì") : string.Format(L("always {0}", "luôn có {0}"), EventText.And(has)));
    }

    private void AddRule()
    {
        if (this._configuration is null)
        {
            return;
        }

        var next = this._configuration.Rules.Count + 1;
        this._new = new FixedItemOptionRule
        {
            Id = $"rule_{next}",
            Enabled = true,
            Label = string.Format(L("Rule {0}", "Quy tắc {0}"), next),
            ItemGroup = 0,
            ItemNumber = -1,
            SourceFilter = "box_event",
            PinLuck = true,
        };
        this._configuration.Rules.Add(this._new);
    }

    private void RemoveRule(int index)
    {
        if (this._configuration is null || index < 0 || index >= this._configuration.Rules.Count)
        {
            return;
        }

        this._configuration.Rules.RemoveAt(index);
    }

    private void RestoreDefaults()
    {
        if (this._configuration is null)
        {
            return;
        }

        this._configuration.Rules = FixedItemOptionsConfiguration.CreateDefaultRules();
        this.ToastService.ShowSuccess(L("Starter fixed option rules restored (click Save to apply).", "Đã khôi phục quy tắc mẫu (bấm Lưu để áp dụng)."));
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<FixedItemOptionsConfiguration>(
                this.PersistenceContextProvider,
                typeof(FixedItemOptionsPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            this._gameConfiguration = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
            this._words = new GameWords(this._gameConfiguration);
            var cfg = saved ?? new FixedItemOptionsConfiguration();
            this._configuration = JsonSerializer.Deserialize<FixedItemOptionsConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new FixedItemOptionsConfiguration();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Fixed Item Options configuration.");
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
            cfg.AreExcellentBitsConverted = true;
            foreach (var r in cfg.Rules)
            {
                r.Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N")[..8] : r.Id.Trim();
                r.Label = (r.Label ?? string.Empty).Trim();
                r.SourceFilter = FixedItemOptionsEngine.NormalizeSourceFilter(r.SourceFilter);
                r.MinLevel = Math.Min((byte)15, r.MinLevel);
                r.MinOptionLevel = Math.Min((byte)7, r.MinOptionLevel);
                r.MinExcellentCount = Math.Clamp(r.MinExcellentCount, 0, 6);
                r.ForcedExcellentBits = Math.Clamp(r.ForcedExcellentBits, 0, 63);
                r.ExcellentBitsBeforeUpdate = null;
            }

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(FixedItemOptionsPlugIn).GUID;

            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<FixedItemOptionsConfiguration>(
                this.PersistenceContextProvider,
                typeof(FixedItemOptionsPlugIn),
                default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(L("Fixed item options saved.", "Đã lưu cài đặt cố định dòng trang bị."));
            this._saves++;
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Fixed Item Options settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
