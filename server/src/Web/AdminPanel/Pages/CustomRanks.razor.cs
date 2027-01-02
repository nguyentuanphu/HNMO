// <copyright file="CustomRanks.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Text.Json;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for <see cref="CustomRanksPlugIn"/> (custom rank/title tiers and achievement keys).
/// </summary>
public partial class CustomRanks : ComponentBase
{
    private CustomRankConfiguration? _configuration;
    private bool _isActive;
    private PlugInSettingsEdit? _edit;
    private bool _isLoading = true;
    private bool _isSaving;
    private IReadOnlyList<CustomRankCharacterRecord> _holders = [];
    private string _grantCharacter = string.Empty;
    private string _grantKey = string.Empty;
    private readonly string _currentServerRealmKey = CustomRanksPlugIn.ResolveCurrentRealmKey();
    private string _studioRealmKey = CustomRanksPlugIn.ResolveCurrentRealmKey();
    private CustomVisualsSliceBuilder.CustomVisualsSlice? _studioSlice;

    private bool IsSelectedStudioRealmCurrent => string.Equals(this._studioRealmKey, this._currentServerRealmKey, StringComparison.OrdinalIgnoreCase);

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private AdminPolicyGuard PolicyGuard { get; set; } = null!;

    [Inject]
    private ILogger<CustomRanks> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private async Task<bool> EnsureAdministratorAsync()
    {
        if (await this.PolicyGuard.IsAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true))
        {
            return true;
        }

        this.ToastService.ShowError(this.L("The operation is not allowed for this caller.", "Bạn không có quyền thực hiện thao tác này."));
        return false;
    }

    private string L(string en, string vi) => IsVi ? vi : en;

    private void RefreshHolders()
    {
        var store = CustomRankStore.Open(this._configuration?.FileName);
        this._holders = store.ListAchievementHolders();
        this.RefreshStudioPack();
    }

    private void RefreshStudioPack()
    {
        var packStore = this.ServiceProvider?.GetService<CustomModulesPackStore>() ?? CustomModulesPackStore.SharedDefault;
        this._studioSlice = CustomVisualsSliceBuilder.BuildSlice(this._studioRealmKey, DateTimeOffset.UtcNow, packStore);
    }

    private void SelectStudioRealm(string realmKey)
    {
        this._studioRealmKey = realmKey;
        this.RefreshStudioPack();
    }

    private async Task GrantStudioKeyAsync(string key)
    {
        this._grantKey = key;
        await this.GrantKeyAsync().ConfigureAwait(true);
    }

    private async Task RevokeStudioKeyAsync(string key)
    {
        this._grantKey = key;
        await this.RevokeKeyAsync().ConfigureAwait(true);
    }

    private void AddTier()
    {
        if (this._configuration is null)
        {
            return;
        }

        var next = this._configuration.Tiers.Count + 1;
        this._configuration.Tiers.Add(new CustomRankTierConfig
        {
            Id = $"rank_{next}",
            Enabled = true,
            Priority = next * 10,
            TitleEn = $"[Rank {next}]",
            TitleVi = $"[Danh Hiệu {next}]",
            ColorHex = "#ffd166",
        });
    }

    private void RemoveTier(int index)
    {
        if (this._configuration is null || index < 0 || index >= this._configuration.Tiers.Count)
        {
            return;
        }

        this._configuration.Tiers.RemoveAt(index);
    }

    private void RestoreDefaults()
    {
        if (this._configuration is null)
        {
            return;
        }

        this._configuration.Tiers = CustomRankConfiguration.CreateDefaultTiers();
        this.ToastService.ShowSuccess(this.L("Restored starter rank tiers (click Save to apply).", "Đã khôi phục danh hiệu mẫu (bấm Lưu để áp dụng)."));
    }

    private async Task GrantKeyAsync()
    {
        if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(this._grantCharacter) || string.IsNullOrWhiteSpace(this._grantKey))
        {
            this.ToastService.ShowError(this.L("Enter both character name and achievement key.", "Vui lòng nhập tên nhân vật và mã thành tựu."));
            return;
        }

        var store = CustomRankStore.Open(this._configuration?.FileName);
        if (store.GrantAchievement(this._grantCharacter, this._grantKey))
        {
            this.RefreshHolders();
            this.ToastService.ShowSuccess(this.L("Achievement key granted.", "Đã trao mã thành tựu."));
        }
        else
        {
            this.ToastService.ShowError(this.L("Character already holds this achievement key.", "Nhân vật đã có mã thành tựu này."));
        }
    }

    private async Task RevokeKeyAsync()
    {
        if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(this._grantCharacter) || string.IsNullOrWhiteSpace(this._grantKey))
        {
            this.ToastService.ShowError(this.L("Enter both character name and achievement key.", "Vui lòng nhập tên nhân vật và mã thành tựu."));
            return;
        }

        var store = CustomRankStore.Open(this._configuration?.FileName);
        if (store.RevokeAchievement(this._grantCharacter, this._grantKey))
        {
            this.RefreshHolders();
            this.ToastService.ShowSuccess(this.L("Achievement key revoked.", "Đã thu hồi mã thành tựu."));
        }
        else
        {
            this.ToastService.ShowError(this.L("Achievement key was not found on this character.", "Không tìm thấy mã thành tựu trên nhân vật này."));
        }
    }

    private IEnumerable<string> SuggestedKeys()
    {
        if (this._configuration is null)
        {
            return [];
        }

        var keys = this._configuration.Tiers
            .SelectMany(t => new[] { t.RequiredAchievementKey, t.Id });

        if (this._studioSlice is { Enabled: true } && this.IsSelectedStudioRealmCurrent)
        {
            keys = keys
                .Concat(this._studioSlice.Titles.Select(t => t.Id))
                .Concat(this._studioSlice.RankBadges.Select(b => $"badge_{b.TierIndex}"));
        }

        return keys
            .Select(CustomRankStore.SanitizeKey)
            .Where(k => k is not null)
            .Select(k => k!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
    }

    private async Task RevokeSingleKeyAsync(string characterName, string achievementKey)
    {
        if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        var store = CustomRankStore.Open(this._configuration?.FileName);
        if (store.RevokeAchievement(characterName, achievementKey))
        {
            this.RefreshHolders();
            this.ToastService.ShowSuccess(this.L("Title/badge revoked.", "Đã thu hồi danh hiệu/huy hiệu."));
        }
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<CustomRankConfiguration>(
                this.PersistenceContextProvider,
                typeof(CustomRanksPlugIn),
                default).ConfigureAwait(true);
            var cfg = saved ?? new CustomRankConfiguration();

            // The settings have a switch of their own, which isn't on the page: it can come in with copied settings.
            this._isActive = isActive && cfg.Enabled;
            this._edit = PlugInSettingsEdit.Of(typeof(CustomRanksPlugIn), saved, this._isActive);
            this._configuration = JsonSerializer.Deserialize<CustomRankConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new CustomRankConfiguration();
            this.RefreshHolders();
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading Custom Ranks configuration."));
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
            foreach (var t in cfg.Tiers)
            {
                t.Id = (t.Id ?? string.Empty).Trim();
                t.TitleEn = (t.TitleEn ?? string.Empty).Trim();
                t.TitleVi = (t.TitleVi ?? string.Empty).Trim();
                t.ColorHex = string.IsNullOrWhiteSpace(t.ColorHex) ? "#ffd166" : t.ColorHex.Trim();
                t.MinLevel = Math.Max(0, t.MinLevel);
                t.MinMasterLevel = Math.Max(0, t.MinMasterLevel);
                t.MinResets = Math.Max(0, t.MinResets);
                t.MinVipLevel = Math.Max(0, t.MinVipLevel);
                t.MinMissionsClaimed = Math.Max(0, t.MinMissionsClaimed);
                t.RequiredAchievementKey = (t.RequiredAchievementKey ?? string.Empty).Trim();
            }

            await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, this._isActive).ConfigureAwait(true);

            this.ToastService.ShowSuccess(this.L("Custom rank settings saved.", "Đã lưu cài đặt danh hiệu tùy chỉnh."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error saving Custom Ranks settings."));
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
