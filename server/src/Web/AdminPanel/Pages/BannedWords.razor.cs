// <copyright file="BannedWords.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for <see cref="BannedWordsPlugIn"/>.
/// </summary>
public partial class BannedWords : ComponentBase
{
    private BannedWordsConfiguration? _configuration;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private string _englishWordsText = string.Empty;
    private string _vietnameseWordsText = string.Empty;
    private string _reservedEnglishWordsText = string.Empty;
    private string _reservedVietnameseWordsText = string.Empty;
    private string _previewSample = string.Empty;
    private bool _previewAsName;
    private BannedWordsMatchResult? _previewResult;
    private Dictionary<string, BannedWordMatchMode> _wordMatchModes = new(StringComparer.OrdinalIgnoreCase);

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private ILogger<BannedWords> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private string L(string en, string vi) => IsVi ? vi : en;

    private void ResetEnglishDefaults() => this.ResetWordList(v => this._englishWordsText = v, BannedWordsConfiguration.DefaultEnglishWords);

    private void ResetVietnameseDefaults() => this.ResetWordList(v => this._vietnameseWordsText = v, BannedWordsConfiguration.DefaultVietnameseWords);

    private void ResetReservedEnglishDefaults() => this.ResetWordList(v => this._reservedEnglishWordsText = v, BannedWordsConfiguration.DefaultEnglishReservedWords);

    private void ResetReservedVietnameseDefaults() => this.ResetWordList(v => this._reservedVietnameseWordsText = v, BannedWordsConfiguration.DefaultVietnameseReservedWords);

    private void ResetWordList(Action<string> assign, IEnumerable<string> defaults)
    {
        assign(string.Join(Environment.NewLine, defaults));
        this.SyncEntryModes();
        this.RunPreview();
    }

    private void SyncEntryModes()
    {
        var baseCfg = this._configuration ?? new BannedWordsConfiguration();
        foreach (var word in this.GetEditableWords())
        {
            if (!this._wordMatchModes.ContainsKey(word))
            {
                this._wordMatchModes[word] = baseCfg.ResolveMatchMode(word);
            }
        }
    }

    private IReadOnlyList<string> GetEditableWords()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var raw in new[] { this._englishWordsText, this._vietnameseWordsText, this._reservedEnglishWordsText, this._reservedVietnameseWordsText })
        {
            foreach (var word in BannedWordsEngine.ParseWordList(raw))
            {
                if (seen.Add(word))
                {
                    list.Add(word);
                }
            }
        }

        return list;
    }

    private IEnumerable<(string Word, BannedWordMatchMode Mode)> GetEditableWordModes()
    {
        var baseCfg = this._configuration ?? new BannedWordsConfiguration();
        foreach (var word in this.GetEditableWords())
        {
            var mode = this._wordMatchModes.TryGetValue(word, out var configured)
                ? configured
                : baseCfg.ResolveMatchMode(word);
            yield return (word, mode);
        }
    }

    private void OnEntryModeChanged(string word, string? value)
    {
        if (Enum.TryParse<BannedWordMatchMode>(value, ignoreCase: true, out var mode))
        {
            this._wordMatchModes[word] = mode;
            this.RunPreview();
        }
    }

    private void RunPreview()
    {
        if (this._configuration is null || string.IsNullOrWhiteSpace(this._previewSample))
        {
            this._previewResult = null;
            return;
        }

        var draft = this.BuildDraftConfiguration();
        this._previewResult = this._previewAsName
            ? BannedWordsEngine.EvaluateName(this._previewSample, draft)
            : BannedWordsEngine.EvaluateChat(this._previewSample, draft);
    }

    private BannedWordsConfiguration BuildDraftConfiguration()
    {
        var baseCfg = this._configuration ?? new BannedWordsConfiguration();
        var enWords = BannedWordsEngine.ParseWordList(this._englishWordsText);
        var viWords = BannedWordsEngine.ParseWordList(this._vietnameseWordsText);
        var reservedEnWords = BannedWordsEngine.ParseWordList(this._reservedEnglishWordsText);
        var reservedViWords = BannedWordsEngine.ParseWordList(this._reservedVietnameseWordsText);
        var modes = new Dictionary<string, BannedWordMatchMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var word in enWords.Concat(viWords).Concat(reservedEnWords).Concat(reservedViWords))
        {
            modes[word] = this._wordMatchModes.TryGetValue(word, out var configured)
                ? configured
                : baseCfg.ResolveMatchMode(word);
        }

        return new BannedWordsConfiguration
        {
            EnglishWords = enWords,
            VietnameseWords = viWords,
            ReservedEnglishWords = reservedEnWords,
            ReservedVietnameseWords = reservedViWords,
            WordMatchModes = modes,
            Migrated = true,
            MigrationNoticeDismissed = baseCfg.MigrationNoticeDismissed,
            ChatAction = baseCfg.ChatAction,
            FilterChat = baseCfg.FilterChat,
            FilterCharacterNames = baseCfg.FilterCharacterNames,
            FilterGuildNames = baseCfg.FilterGuildNames,
            IgnoreVietnameseDiacritics = baseCfg.IgnoreVietnameseDiacritics,
            CheckNameSubstrings = baseCfg.CheckNameSubstrings,
            ExemptGameMasters = baseCfg.ExemptGameMasters,
        };
    }

    private async Task DismissMigrationNoticeAsync()
    {
        if (this._configuration is null)
        {
            return;
        }

        this._configuration.MigrationNoticeDismissed = true;
        using var pageSave = PageSave.Begin(this.Services, this.Navigation);
        await this.SaveAsync().ConfigureAwait(true);
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<BannedWordsConfiguration>(
                this.PersistenceContextProvider,
                typeof(BannedWordsPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            var cfg = saved ?? new BannedWordsConfiguration();
            cfg = JsonSerializer.Deserialize<BannedWordsConfiguration>(JsonSerializer.Serialize(cfg)) ?? new BannedWordsConfiguration();
            this._configuration = cfg;

            this._englishWordsText = string.Join(Environment.NewLine, cfg.EnglishWords ?? []);
            this._vietnameseWordsText = string.Join(Environment.NewLine, cfg.VietnameseWords ?? []);
            this._reservedEnglishWordsText = string.Join(Environment.NewLine, cfg.ReservedEnglishWords ?? []);
            this._reservedVietnameseWordsText = string.Join(Environment.NewLine, cfg.ReservedVietnameseWords ?? []);
            this._wordMatchModes = new Dictionary<string, BannedWordMatchMode>(StringComparer.OrdinalIgnoreCase);
            foreach (var word in (cfg.EnglishWords ?? [])
                .Concat(cfg.VietnameseWords ?? [])
                .Concat(cfg.ReservedEnglishWords ?? [])
                .Concat(cfg.ReservedVietnameseWords ?? []))
            {
                this._wordMatchModes[word] = cfg.ResolveMatchMode(word);
            }

            this._previewResult = null;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Banned Words configuration.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is null)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            var cfg = this.BuildDraftConfiguration();
            this._configuration = cfg;

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(BannedWordsPlugIn).GUID;

            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<BannedWordsConfiguration>(
                this.PersistenceContextProvider,
                typeof(BannedWordsPlugIn),
                default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(this.L("Saved Banned Words settings.", "Đã lưu cài đặt bộ lọc từ cấm."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Banned Words settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
