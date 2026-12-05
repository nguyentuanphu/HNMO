// <copyright file="S9Systems.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Globalization;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for Season 9 progression and combat systems (<c>/s9-systems</c>).
/// </summary>
public partial class S9Systems : ComponentBase
{
    private SeasonNineSystemsConfiguration? _configuration;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _showHelp;
    private string _lang = "en";
    private string? _statusMessage;
    private string _muunCostsText = string.Empty;
    private string _muunSearch = string.Empty;
    private string _muunOptionSearch = string.Empty;
    private string _errtelSearch = string.Empty;
    private bool _showMuunPets;
    private bool _showMuunOptions;
    private bool _showErrtelOptions;
    private bool _showErrtelRates;
    private bool _statusIsError;
    private List<EditableMuunPet> _muunPets = [];
    private List<EditableMuunOption> _muunOptions = [];
    private List<PentagramMonsterElement> _monsterElements = [];
    private List<PentagramGradeSetting> _pentagramGrades = [];
    private List<ErrtelOptionSetting> _errtelOptions = [];
    private List<ErrtelExtractionRateSetting> _errtelExtractionRates = [];

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<S9Systems> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        var iso = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        this._lang = iso switch
        {
            "vi" => "vi",
            "de" => "de",
            "zh" => "zh-CN",
            _ => "en",
        };
        await this.LoadAsync().ConfigureAwait(true);
    }

    private void SetLanguage(string lang) => this._lang = lang;

    private string T(string en, string vi, string de, string zh) => this._lang switch
    {
        "vi" => vi,
        "de" => de,
        "zh-CN" => zh,
        _ => en,
    };

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<SeasonNineSystemsConfiguration>(
                this.PersistenceContextProvider,
                typeof(SeasonNineSystemsPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            var cfg = saved ?? new SeasonNineSystemsConfiguration();
            this._configuration = JsonSerializer.Deserialize<SeasonNineSystemsConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new SeasonNineSystemsConfiguration();

            // The tables are shown as they apply: the saved ones, or the built-in ones.
            this._muunCostsText = string.Join(", ", this._configuration.MuunLevelUpEnergyCosts ?? []);
            var pets = this._configuration.MuunPets is { Count: > 0 } savedPets
                ? savedPets
                : SeasonNineSystemsCatalog.Muuns;
            this._muunPets = pets.Select(EditableMuunPet.FromSpec).ToList();

            var options = this._configuration.MuunOptions is { Count: > 0 } savedOptions
                ? savedOptions
                : SeasonNineSystemsCatalog.MuunOptions;
            this._muunOptions = options.Select(EditableMuunOption.FromSpec).ToList();

            this._monsterElements = (this._configuration.MonsterElements ?? [])
                .Select(m => new PentagramMonsterElement { MonsterNumber = m.MonsterNumber, Element = m.Element })
                .ToList();

            this._pentagramGrades = (this._configuration.PentagramGrades is { Count: > 0 } grades
                ? grades
                : SeasonNineSystemsCatalog.Pentagrams.Select(p => new PentagramGradeSetting
                {
                    PentagramNumber = p.ItemNumber,
                    Grade = p.Grade,
                }))
                .Select(g => new PentagramGradeSetting { PentagramNumber = g.PentagramNumber, Grade = g.Grade })
                .ToList();

            this._errtelOptions = (this._configuration.ErrtelOptions is { Count: > 0 } errtels
                ? errtels
                : PentagramData.Options(null))
                .Select(o => new ErrtelOptionSetting
                {
                    Index = o.Index,
                    ErrtelNumber = o.ErrtelNumber,
                    Rank = o.Rank,
                    Rate = o.Rate,
                    ValueLv0 = o.ValueLv0,
                    ValueLv5 = o.ValueLv5,
                    ValueLv10 = o.ValueLv10,
                    Name = o.Name,
                    Values = o.Values?.ToArray(),
                    MixRates = o.MixRates?.ToArray(),
                })
                .ToList();

            this._errtelExtractionRates = (this._configuration.ErrtelExtractionRates is { Count: > 0 } rates
                ? rates
                : SeasonNineSystemsCatalog.ErrtelExtractionRates.Select(r => new ErrtelExtractionRateSetting
                {
                    Rank = r.Rank,
                    Level = r.Level,
                    Rate = r.RateOutOf10000,
                }))
                .Select(r => new ErrtelExtractionRateSetting { Rank = r.Rank, Level = r.Level, Rate = r.Rate })
                .ToList();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Season 9 systems settings.");
            this._statusIsError = true;
            this._statusMessage = ex.Message;
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private IEnumerable<EditableMuunPet> FilteredMuunPets => string.IsNullOrWhiteSpace(this._muunSearch)
        ? this._muunPets
        : this._muunPets.Where(p =>
            p.Name.Contains(this._muunSearch.Trim(), StringComparison.OrdinalIgnoreCase)
            || p.Id.ToString(CultureInfo.InvariantCulture).Contains(this._muunSearch.Trim(), StringComparison.OrdinalIgnoreCase)
            || $"{p.ItemGroup}:{p.ItemNumber}".Contains(this._muunSearch.Trim(), StringComparison.OrdinalIgnoreCase));

    private IEnumerable<EditableMuunOption> FilteredMuunOptions => string.IsNullOrWhiteSpace(this._muunOptionSearch)
        ? this._muunOptions
        : this._muunOptions.Where(o =>
            o.Name.Contains(this._muunOptionSearch.Trim(), StringComparison.OrdinalIgnoreCase)
            || o.Index.ToString(CultureInfo.InvariantCulture).Contains(this._muunOptionSearch.Trim(), StringComparison.OrdinalIgnoreCase));

    private IEnumerable<ErrtelOptionSetting> FilteredErrtelOptions => string.IsNullOrWhiteSpace(this._errtelSearch)
        ? this._errtelOptions
        : this._errtelOptions.Where(o =>
            o.Name.Contains(this._errtelSearch.Trim(), StringComparison.OrdinalIgnoreCase)
            || o.ErrtelNumber.ToString(CultureInfo.InvariantCulture).Contains(this._errtelSearch.Trim(), StringComparison.OrdinalIgnoreCase)
            || o.Index.ToString(CultureInfo.InvariantCulture).Contains(this._errtelSearch.Trim(), StringComparison.OrdinalIgnoreCase));

    private void AddMuunPet()
    {
        var nextId = this._muunPets.Count > 0 ? this._muunPets.Max(p => p.Id) + 1 : 1;
        this._muunPets.Add(new EditableMuunPet { Id = nextId, ItemGroup = 13, MaxRank = 3, Name = $"Muun {nextId}" });
        this._showMuunPets = true;
    }

    private void AddMuunOption()
    {
        var nextIndex = this._muunOptions.Count > 0 ? this._muunOptions.Max(o => o.Index) + 1 : 1;
        this._muunOptions.Add(new EditableMuunOption { Index = nextIndex, Name = $"Option {nextIndex}" });
        this._showMuunOptions = true;
    }

    private void AddMonsterElement()
    {
        this._monsterElements.Add(new PentagramMonsterElement { MonsterNumber = 0, Element = PentagramElement.Fire });
    }

    private void AddPentagramGrade()
    {
        this._pentagramGrades.Add(new PentagramGradeSetting { PentagramNumber = 200, Grade = 1 });
    }

    private void AddErrtelOption()
    {
        var nextIndex = this._errtelOptions.Count > 0 ? this._errtelOptions.Max(o => o.Index) + 1 : 1;
        this._errtelOptions.Add(new ErrtelOptionSetting
        {
            Index = nextIndex,
            ErrtelNumber = 221,
            Rank = 1,
            Rate = 100,
            Name = $"Option {nextIndex} +%d",
        });
        this._showErrtelOptions = true;
    }

    private void AddErrtelExtractionRate()
    {
        this._errtelExtractionRates.Add(new ErrtelExtractionRateSetting { Rank = 1, Level = 0, Rate = 10000 });
        this._showErrtelRates = true;
    }

    private void ResetMuunPetsToDefault()
    {
        this._muunPets = SeasonNineSystemsCatalog.Muuns.Select(EditableMuunPet.FromSpec).ToList();
    }

    private void ResetMuunOptionsToDefault()
    {
        this._muunOptions = SeasonNineSystemsCatalog.MuunOptions.Select(EditableMuunOption.FromSpec).ToList();
    }

    private void ResetPentagramGradesToDefault()
    {
        this._pentagramGrades = SeasonNineSystemsCatalog.Pentagrams
            .Select(p => new PentagramGradeSetting { PentagramNumber = p.ItemNumber, Grade = p.Grade })
            .ToList();
    }

    private void ResetErrtelOptionsToDefault()
    {
        this._errtelOptions = PentagramData.Options(null)
            .Select(o => new ErrtelOptionSetting
            {
                Index = o.Index,
                ErrtelNumber = o.ErrtelNumber,
                Rank = o.Rank,
                Rate = o.Rate,
                ValueLv0 = o.ValueLv0,
                ValueLv5 = o.ValueLv5,
                ValueLv10 = o.ValueLv10,
                Name = o.Name,
                Values = o.Values?.ToArray(),
                MixRates = o.MixRates?.ToArray(),
            })
            .ToList();
    }

    private void ResetErrtelExtractionRatesToDefault()
    {
        this._errtelExtractionRates = SeasonNineSystemsCatalog.ErrtelExtractionRates
            .Select(r => new ErrtelExtractionRateSetting { Rank = r.Rank, Level = r.Level, Rate = r.RateOutOf10000 })
            .ToList();
    }

    /// <summary>
    /// Reads the Muun cost list and the structured Season 9 tables into the configuration; tables equal to the built-in
    /// defaults are saved as empty/none, so built-in values continue applying automatically.
    /// </summary>
    /// <param name="cfg">The configuration to save.</param>
    /// <returns><c>false</c> (with a message) when a field can't be read.</returns>
    private bool TryReadTables(SeasonNineSystemsConfiguration cfg)
    {
        try
        {
            var costs = new List<int>();
            foreach (var part in this._muunCostsText.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                costs.Add(Math.Max(0, int.Parse(part, CultureInfo.InvariantCulture)));
            }

            cfg.MuunLevelUpEnergyCosts = costs;

            var pets = this._muunPets.Select(p => p.ToSpec()).ToList();
            var options = this._muunOptions.Select(o => o.ToSpec()).ToList();
            cfg.MuunPets = pets.SequenceEqual(SeasonNineSystemsCatalog.Muuns) ? null : pets;
            cfg.MuunOptions = options.SequenceEqual(SeasonNineSystemsCatalog.MuunOptions) ? null : options;

            cfg.MonsterElements = this._monsterElements
                .Where(m => m.MonsterNumber > 0)
                .Select(m => new PentagramMonsterElement { MonsterNumber = m.MonsterNumber, Element = m.Element })
                .ToList();

            var defaultGrades = SeasonNineSystemsCatalog.Pentagrams
                .Select(p => (p.ItemNumber, p.Grade))
                .ToList();
            var currentGrades = this._pentagramGrades
                .Select(g => (g.PentagramNumber, (byte)Math.Clamp((int)g.Grade, 1, 3)))
                .ToList();
            cfg.PentagramGrades = currentGrades.SequenceEqual(defaultGrades)
                ? []
                : currentGrades.Select(g => new PentagramGradeSetting { PentagramNumber = g.PentagramNumber, Grade = g.Item2 }).ToList();

            var defaultErrtelJson = JsonSerializer.Serialize(PentagramData.Options(null));
            var currentErrtelJson = JsonSerializer.Serialize(this._errtelOptions);
            cfg.ErrtelOptions = string.Equals(currentErrtelJson, defaultErrtelJson, StringComparison.Ordinal)
                ? []
                : this._errtelOptions;

            var defaultRates = SeasonNineSystemsCatalog.ErrtelExtractionRates
                .Select(r => (r.Rank, r.Level, r.RateOutOf10000))
                .ToList();
            var currentRates = this._errtelExtractionRates
                .Select(r => (r.Rank, r.Level, r.Rate))
                .ToList();
            cfg.ErrtelExtractionRates = currentRates.SequenceEqual(defaultRates)
                ? []
                : this._errtelExtractionRates;

            return true;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            this._statusIsError = true;
            this._statusMessage = this.T(
                $"The Season 9 tables couldn't be read: {ex.Message}",
                $"Không đọc được bảng Season 9: {ex.Message}",
                $"Die Season-9-Tabellen konnten nicht gelesen werden: {ex.Message}",
                $"无法读取第 9 赛季表：{ex.Message}");
            this.ToastService.ShowError(this._statusMessage);
            this._isSaving = false;
            return false;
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
            cfg.Enabled = this._isActive;
            cfg.MasterLevelMaxCap = (short)Math.Clamp((int)cfg.MasterLevelMaxCap, 200, 400);
            cfg.ShieldBurnSdPercent = Math.Clamp(cfg.ShieldBurnSdPercent, 1, 100);
            cfg.SpellOfProtectionDefensePct = Math.Clamp(cfg.SpellOfProtectionDefensePct, 1, 100);
            if (!this.TryReadTables(cfg))
            {
                return;
            }

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(SeasonNineSystemsPlugIn).GUID;

            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<SeasonNineSystemsConfiguration>(
                this.PersistenceContextProvider,
                typeof(SeasonNineSystemsPlugIn),
                default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this._statusMessage = this.T("Season 9 systems settings saved.", "Đã lưu cấu hình hệ thống Season 9.", "Season-9-Systemeinstellungen gespeichert.", "第 9 赛季系统配置已保存。");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Season 9 systems settings.");
            this._statusIsError = true;
            this._statusMessage = ex.Message;
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private sealed class EditableMuunPet
    {
        public int Id { get; set; }

        public byte ItemGroup { get; set; }

        public short ItemNumber { get; set; }

        public byte MuunType { get; set; }

        public byte MaxRank { get; set; }

        public int OptionIndex { get; set; }

        public byte AddOptionType { get; set; }

        public int AddOptionValue { get; set; }

        public int EvolutionItemGroup { get; set; }

        public short EvolutionItemNumber { get; set; }

        public int SkillDelayMs { get; set; }

        public string Name { get; set; } = string.Empty;

        public string StartDate { get; set; } = string.Empty;

        public string EndDate { get; set; } = string.Empty;

        public static EditableMuunPet FromSpec(SeasonNineSystemsCatalog.MuunSpec s) => new()
        {
            Id = s.Id,
            ItemGroup = s.ItemGroup,
            ItemNumber = s.ItemNumber,
            MuunType = s.MuunType,
            MaxRank = s.MaxRank,
            OptionIndex = s.OptionIndex,
            AddOptionType = s.AddOptionType,
            AddOptionValue = s.AddOptionValue,
            EvolutionItemGroup = s.EvolutionItemGroup,
            EvolutionItemNumber = s.EvolutionItemNumber,
            SkillDelayMs = s.SkillDelayMs,
            Name = s.Name,
            StartDate = s.StartDate,
            EndDate = s.EndDate,
        };

        public SeasonNineSystemsCatalog.MuunSpec ToSpec() => new(
            this.Id,
            this.ItemGroup,
            this.ItemNumber,
            this.MuunType,
            this.MaxRank,
            this.OptionIndex,
            this.AddOptionType,
            this.AddOptionValue,
            this.EvolutionItemGroup,
            this.EvolutionItemNumber,
            this.SkillDelayMs,
            this.Name,
            this.StartDate,
            this.EndDate);
    }

    private sealed class EditableMuunOption
    {
        public int Index { get; set; }

        public int OptionType { get; set; }

        public int ValueEvolved { get; set; }

        public int ValueLv1 { get; set; }

        public int ValueLv2 { get; set; }

        public int ValueLv3 { get; set; }

        public int ValueLv4 { get; set; }

        public int ValueLv5 { get; set; }

        public int ConditionType { get; set; }

        public int ConditionValue1 { get; set; }

        public int ConditionValue2 { get; set; }

        public string Name { get; set; } = string.Empty;

        public static EditableMuunOption FromSpec(SeasonNineSystemsCatalog.MuunOptionSpec s) => new()
        {
            Index = s.Index,
            OptionType = s.OptionType,
            ValueEvolved = s.ValueEvolved,
            ValueLv1 = s.ValueLv1,
            ValueLv2 = s.ValueLv2,
            ValueLv3 = s.ValueLv3,
            ValueLv4 = s.ValueLv4,
            ValueLv5 = s.ValueLv5,
            ConditionType = s.ConditionType,
            ConditionValue1 = s.ConditionValue1,
            ConditionValue2 = s.ConditionValue2,
            Name = s.Name,
        };

        public SeasonNineSystemsCatalog.MuunOptionSpec ToSpec() => new(
            this.Index,
            this.OptionType,
            this.ValueEvolved,
            this.ValueLv1,
            this.ValueLv2,
            this.ValueLv3,
            this.ValueLv4,
            this.ValueLv5,
            this.ConditionType,
            this.ConditionValue1,
            this.ConditionValue2,
            this.Name);
    }
}
