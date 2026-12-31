// <copyright file="RateTuning.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for <see cref="RateTuningPlugIn"/> (<c>/rate-tuning</c>).
/// </summary>
public partial class RateTuning : ComponentBase
{
    private const int SetPartySize = 3;
    private const int MaximumPartyPercent = 10000;

    private List<PartyExpBonusEntry> _partyBonuses = [];
    private RateTuningConfiguration? _configuration;
    private PlugInSettingsEdit? _edit;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private string? _statusMessage;
    private string? _savedText;
    private bool _statusIsError;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<RateTuning> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override async Task OnInitializedAsync() => await this.LoadAsync().ConfigureAwait(true);

    private string L(string en, string vi) => IsVi ? vi : en;

    /// <summary>The settings on the page as text, to tell whether something isn't saved yet.</summary>
    private string CurrentText() => this._isActive + JsonSerializer.Serialize(this._configuration);

    private static List<PartyExpBonusEntry> CreatePartyBonuses(IReadOnlyCollection<PartyExpBonusEntry> stored)
        => RateTuningPlugIn.DefaultPartyExpBonuses
            .Select(standard => stored.FirstOrDefault(s => s.PartySize == standard.PartySize) ?? standard)
            .Select(e => new PartyExpBonusEntry { PartySize = e.PartySize, ExpPercent = e.ExpPercent, DifferentClassesExpPercent = e.DifferentClassesExpPercent })
            .ToList();

    private static bool IsStandard(PartyExpBonusEntry entry)
        => RateTuningPlugIn.DefaultPartyExpBonuses.Any(s => s.PartySize == entry.PartySize
                                                           && s.ExpPercent == entry.ExpPercent
                                                           && s.DifferentClassesExpPercent == entry.DifferentClassesExpPercent);

    private void ResetPartyBonuses() => this._partyBonuses = CreatePartyBonuses([]);

    // Nothing is stored while all values are the usual ones. Sizes which the table doesn't show stay as they are.
    private void ApplyPartyBonuses(RateTuningConfiguration configuration)
    {
        foreach (var entry in this._partyBonuses)
        {
            entry.ExpPercent = Math.Clamp(entry.ExpPercent, 1, MaximumPartyPercent);
            entry.DifferentClassesExpPercent = Math.Clamp(entry.DifferentClassesExpPercent, 0, MaximumPartyPercent);
        }

        var others = configuration.PartyExpBonuses.Where(e => this._partyBonuses.All(p => p.PartySize != e.PartySize)).ToList();
        configuration.PartyExpBonuses = others.Count == 0 && this._partyBonuses.All(IsStandard)
            ? []
            : [.. this._partyBonuses.Concat(others).OrderBy(e => e.PartySize)];
    }

    private void ResetClassRates()
    {
        if (this._configuration is null)
        {
            return;
        }

        this._configuration.ClassDamageRates = RateTuningConfiguration.CreateDefaultClassRates();
        this._statusIsError = false;
        this._statusMessage = this.L("Class damage multipliers reset to 100% (click Save to apply).", "Đã đặt lại tỉ lệ sát thương các phái về 100% (nhấn Lưu để áp dụng).");
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<RateTuningConfiguration>(
                this.PersistenceContextProvider,
                typeof(RateTuningPlugIn),
                default).ConfigureAwait(true);
            this._edit = PlugInSettingsEdit.Of(typeof(RateTuningPlugIn), saved, isActive);
            this._isActive = isActive;
            var cfg = saved ?? new RateTuningConfiguration();
            var clone = JsonSerializer.Deserialize<RateTuningConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new RateTuningConfiguration();
            if (clone.ClassDamageRates.Count == 0)
            {
                clone.ClassDamageRates = RateTuningConfiguration.CreateDefaultClassRates();
            }

            this._partyBonuses = CreatePartyBonuses(clone.PartyExpBonuses);
            this._configuration = clone;
            this._savedText = this.CurrentText();
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "Error loading RateTuning configuration.");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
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
            var validation = GameplayBalanceConfigValidator.ValidateRateTuningJewelBounds(cfg);
            if (!validation.IsValid)
            {
                this._statusIsError = true;
                var firstError = validation.Issues.First(i => i.Severity == BalanceValidationSeverity.Error);
                this._statusMessage = IsVi ? firstError.MessageVi : firstError.MessageEn;
                this.ToastService.ShowError(this._statusMessage);
                return;
            }

            if (validation.HasWarnings)
            {
                var firstWarning = validation.Issues.First(i => i.Severity == BalanceValidationSeverity.Warning);
                this.ToastService.ShowWarning(IsVi ? firstWarning.MessageVi : firstWarning.MessageEn);
            }

            cfg.SoulSuccessRatePercent = Math.Clamp(cfg.SoulSuccessRatePercent, 0, 100);
            cfg.SoulLuckBonusPercent = Math.Clamp(cfg.SoulLuckBonusPercent, 0, 100);
            cfg.LifeSuccessRatePercent = Math.Clamp(cfg.LifeSuccessRatePercent, 0, 100);
            cfg.MaxLifeOptionLevel = Math.Clamp(cfg.MaxLifeOptionLevel, 1, 7);
            cfg.BroadcastMinChaosMixLevel = Math.Clamp(cfg.BroadcastMinChaosMixLevel, 10, 15);
            cfg.ZenDropMultiplierPercent = Math.Clamp(cfg.ZenDropMultiplierPercent, 10, 1000);
            this.ApplyPartyBonuses(cfg);
            foreach (var entry in cfg.ClassDamageRates)
            {
                entry.PvpDamagePercent = Math.Clamp(entry.PvpDamagePercent, 10, 500);
                entry.PvmDamagePercent = Math.Clamp(entry.PvmDamagePercent, 10, 500);
            }

            var hasOtherChanges = await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, this._isActive).ConfigureAwait(true);

            this._savedText = this.CurrentText();
            this._statusMessage = this.L("Rate tuning settings saved.", "Đã lưu cài đặt tỉ lệ & cân bằng.");
            this.ToastService.ShowSuccess(this._statusMessage);
            if (hasOtherChanges)
            {
                await this.LoadAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "RateTuning.SaveAsync failed");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
