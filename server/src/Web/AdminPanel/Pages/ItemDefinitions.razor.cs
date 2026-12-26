// <copyright file="ItemDefinitions.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.ItemDefinitions;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin panel page for managing item definitions (server <see cref="GameConfiguration.Items"/> + live EN/VI web game sync).
/// </summary>
public partial class ItemDefinitions : ComponentBase
{
    private const int PageSize = 30;

    private GameConfiguration? _gameConfiguration;
    private IContext? _persistenceContext;
    private List<ItemDefinition> _items = [];
    private Dictionary<string, ItemClientMetadata> _overrides = new(StringComparer.Ordinal);
    private ItemClientMetadata? _editing;
    private bool _isNewItem;
    private ItemSlotType? _newItemSlot;
    private HashSet<CharacterClass> _newItemClasses = [];
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _onlyCustomized;
    private bool _autoSyncDataOnSave;
    private int _selectedGroupFilter = -1;
    private string _searchTerm = string.Empty;
    private int _pageIndex;
    private string? _resolvedDataRoot;
    private string? _statusMessage;
    private string? _statusErrorDetail;
    private bool _statusIsError;

    [Inject]
    private IDataSource<GameConfiguration> DataSource { get; set; } = null!;

    [Inject]
    private IHostSettingsService HostSettingsService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<ItemDefinitions> Logger { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private bool IsHostComputer =>
        this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext is { } http
        && HostComputerRequest.IsFromHostComputer(http);

    private string DisplayDataRootName =>
        this._resolvedDataRoot is null ? string.Empty : FolderSeatStatus.DisplayNameOf(this._resolvedDataRoot);

    private bool HasFullDataRootPath =>
        this._resolvedDataRoot is not null && FolderSeatStatus.LooksLikeFullPath(this._resolvedDataRoot);

    private List<ItemDefinition> FilteredItems => this._items
        .Where(item => this._selectedGroupFilter < 0 || item.Group == this._selectedGroupFilter)
        .Where(item => !this._onlyCustomized || this.HasOverride(item.Group, item.Number))
        .Where(this.MatchesSearch)
        .ToList();

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(this.FilteredItems.Count / (double)PageSize));

    private List<ItemDefinition> PagedItems
    {
        get
        {
            var filtered = this.FilteredItems;
            var safePage = Math.Clamp(this._pageIndex, 0, Math.Max(0, this.TotalPages - 1));
            return filtered.Skip(safePage * PageSize).Take(PageSize).ToList();
        }
    }

    private ItemDefinition? SavedItem => this._isNewItem || this._editing is not { } model
        ? null
        : this._items.FirstOrDefault(i => i.Group == model.Group && i.Number == model.Number);

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private string L(string en, string vi) => IsVi ? vi : en;

    private string SafeErrorMessage(Exception ex)
    {
        var scrubbed = FolderSeatStatus.ScrubPaths(ex.Message, this._resolvedDataRoot, this.HostSettingsService.SettingsFilePath, ItemDefinitionStateStore.FilePath);
        this._statusErrorDetail = this.IsHostComputer && !string.Equals(ex.Message, scrubbed, StringComparison.Ordinal)
            ? ex.Message
            : null;
        return scrubbed;
    }

    private bool HasOverride(byte group, short number) =>
        this._overrides.ContainsKey(ItemClientMetadata.FormatKey(group, number));

    private bool MatchesSearch(ItemDefinition item)
    {
        if (string.IsNullOrWhiteSpace(this._searchTerm))
        {
            return true;
        }

        var term = this._searchTerm.Trim();
        var key = ItemClientMetadata.FormatKey(item.Group, item.Number);
        if (key.Contains(term, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var row = this.BuildPreviewRow(item);
        return row.NameEn.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.NameVi.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private ItemClientMetadata BuildPreviewRow(ItemDefinition item)
    {
        var key = ItemClientMetadata.FormatKey(item.Group, item.Number);
        this._overrides.TryGetValue(key, out var existing);
        return ItemDefinitionStateStore.FromDefinition(item, existing);
    }

    private string FormatRequirements(ItemClientMetadata meta)
    {
        var parts = new List<string>();
        if (meta.LevelRequirement > 0)
        {
            parts.Add(this.L($"Level {meta.LevelRequirement}", $"Cấp {meta.LevelRequirement}"));
        }

        if (meta.StrengthRequirement > 0)
        {
            parts.Add(this.L($"Strength {meta.StrengthRequirement}", $"Sức mạnh {meta.StrengthRequirement}"));
        }

        if (meta.AgilityRequirement > 0)
        {
            parts.Add(this.L($"Agility {meta.AgilityRequirement}", $"Nhanh nhẹn {meta.AgilityRequirement}"));
        }

        if (meta.VitalityRequirement > 0)
        {
            parts.Add(this.L($"Vitality {meta.VitalityRequirement}", $"Thể lực {meta.VitalityRequirement}"));
        }

        if (meta.EnergyRequirement > 0)
        {
            parts.Add(this.L($"Energy {meta.EnergyRequirement}", $"Năng lượng {meta.EnergyRequirement}"));
        }

        if (meta.LeadershipRequirement > 0)
        {
            parts.Add(this.L($"Command {meta.LeadershipRequirement}", $"Mệnh lệnh {meta.LeadershipRequirement}"));
        }

        return parts.Count == 0 ? "-" : string.Join(" / ", parts);
    }

    private static string DisplayName(ItemClientMetadata meta) =>
        IsVi && !string.IsNullOrWhiteSpace(meta.NameVi) ? meta.NameVi : meta.NameEn;

    private static string DisplayTooltip(ItemClientMetadata meta) =>
        IsVi
            ? (string.IsNullOrWhiteSpace(meta.TooltipTextVi) ? meta.TooltipTextEn : meta.TooltipTextVi)
            : (string.IsNullOrWhiteSpace(meta.TooltipTextEn) ? meta.TooltipTextVi : meta.TooltipTextEn);

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var settings = this.HostSettingsService.Load();
            this._resolvedDataRoot = ItemClientDataSync.TryResolveDataRoot(settings.DataPath);
            this._persistenceContext = await this.DataSource.GetContextAsync(default).ConfigureAwait(true);
            this._gameConfiguration = await this.DataSource.GetOwnerAsync(cancellationToken: default).ConfigureAwait(true);
            this._items = this._gameConfiguration.Items
                .OrderBy(i => i.Group)
                .ThenBy(i => i.Number)
                .ToList();
            this._overrides = ItemDefinitionStateStore.GetAll()
                .ToDictionary(x => x.Key, StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed loading Item Definitions.");
            this._statusMessage = this.SafeErrorMessage(ex);
            this._statusIsError = true;
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void StartNewItem()
    {
        var defaultGroup = (byte)Math.Clamp(this._selectedGroupFilter >= 0 ? this._selectedGroupFilter : 0, 0, 15);
        var usedNumbers = this._items.Where(i => i.Group == defaultGroup).Select(i => (int)i.Number).ToHashSet();
        short nextNumber = 50;
        while (usedNumbers.Contains(nextNumber) && nextNumber < 511)
        {
            nextNumber++;
        }

        this._isNewItem = true;
        this._newItemSlot = null;
        this._newItemClasses = [];
        this._editing = new ItemClientMetadata
        {
            Group = defaultGroup,
            Number = nextNumber,
            NameEn = "Custom HNMO Item",
            NameVi = "Vật Phẩm Tùy Chỉnh",
            Width = 1,
            Height = 2,
            DropLevel = 10,
            MaximumItemLevel = 15,
            Durability = 30,
            BuyPrice = 10000,
            DropsFromMonsters = false,
            GlowColor = "gold",
            ModelSourceGroup = defaultGroup,
            ModelSourceNumber = 0,
        };
        this._statusMessage = null;
    }

    private void StartEditItem(ItemDefinition item)
    {
        this._isNewItem = false;
        this._editing = this.BuildPreviewRow(item);
        this._statusMessage = null;
    }

    private void CancelEdit()
    {
        this._editing = null;
        this._isNewItem = false;
    }

    private async Task SaveEditingItemAsync()
    {
        if (this._editing is not { } model || this._gameConfiguration is null || this._persistenceContext is null)
        {
            return;
        }

        this._statusMessage = null;
        this._statusErrorDetail = null;
        this._statusIsError = false;

        if (string.IsNullOrWhiteSpace(model.NameEn))
        {
            this._statusIsError = true;
            this._statusMessage = this.L("English item name is required.", "Bắt buộc nhập tên tiếng Anh của vật phẩm.");
            return;
        }

        if (model.Width < 1 || model.Width > 8 || model.Height < 1 || model.Height > 8)
        {
            this._statusIsError = true;
            this._statusMessage = this.L("Width and Height must be between 1 and 8 cells.", "Chiều rộng và chiều cao phải từ 1 đến 8 ô.");
            return;
        }

        if (model.BuyPrice is < 0 or > 2_000_000_000)
        {
            this._statusIsError = true;
            this._statusMessage = this.L("The price can't be negative or above 2 billion zen.", "Giá không được âm hoặc quá 2 tỷ zen.");
            return;
        }

        if (!string.IsNullOrWhiteSpace(model.GlowColor) && string.IsNullOrEmpty(ItemClientDataSync.NormalizeGlowColor(model.GlowColor)))
        {
            this._statusIsError = true;
            this._statusMessage = this.L("Glow color must match a preset name or #rrggbb hex code.", "Màu phát sáng phải là tên chuẩn hoặc mã hex #rrggbb.");
            return;
        }

        if (this._isNewItem && this._newItemSlot is not null && this._newItemClasses.Count == 0)
        {
            this._statusIsError = true;
            this._statusMessage = this.L("Tick at least one class which can wear the item.", "Hãy chọn ít nhất một class mặc được vật phẩm.");
            return;
        }

        this._isSaving = true;
        try
        {
            var existing = this._gameConfiguration.Items.FirstOrDefault(i => i.Group == model.Group && i.Number == model.Number);
            if (this._isNewItem)
            {
                if (existing is not null)
                {
                    this._statusIsError = true;
                    this._statusMessage = this.L(
                        $"Item {model.Group}:{model.Number} already exists. Pick a free number or edit the existing row.",
                        $"Vật phẩm {model.Group}:{model.Number} đã tồn tại. Hãy chọn số hiệu khác hoặc sửa dòng sẵn có.");
                    return;
                }

                existing = this._persistenceContext.CreateNew<ItemDefinition>();
                existing.Group = model.Group;
                existing.Number = model.Number;
                existing.ItemSlot = this._newItemSlot;
                foreach (var characterClass in this._newItemClasses)
                {
                    existing.QualifiedCharacters.Add(characterClass);
                }

                this._gameConfiguration.Items.Add(existing);
            }
            else if (existing is null)
            {
                this._statusIsError = true;
                this._statusMessage = this.L("Selected item no longer exists in configuration.", "Vật phẩm đã chọn không còn trong cấu hình.");
                return;
            }

            if (!this._isNewItem && !this.HasOverride(model.Group, model.Number))
            {
                model.Original = ItemDefinitionStateStore.FromDefinition(existing);
            }

            ItemDefinitionStateStore.ApplyToDefinition(existing, model, this._gameConfiguration, this._persistenceContext);
            if (!await this._persistenceContext.SaveChangesAsync().ConfigureAwait(true))
            {
                await this.DataSource.DiscardChangesAsync().ConfigureAwait(true);
                this._persistenceContext = await this.DataSource.GetContextAsync(default).ConfigureAwait(true);
                this._gameConfiguration = await this.DataSource.GetOwnerAsync(cancellationToken: default).ConfigureAwait(true);
                this._items = this._gameConfiguration.Items.OrderBy(i => i.Group).ThenBy(i => i.Number).ToList();
                this._statusIsError = true;
                this._statusMessage = this.L("Could not save changes to the database.", "Không thể lưu thay đổi vào cơ sở dữ liệu.");
                this.ToastService.ShowError(this._statusMessage);
                return;
            }

            var snapshot = ItemDefinitionStateStore.Upsert(model);
            this._overrides = snapshot.ToDictionary(x => x.Key, StringComparer.Ordinal);
            this._items = this._gameConfiguration.Items.OrderBy(i => i.Group).ThenBy(i => i.Number).ToList();

            var syncedFilesText = string.Empty;
            if (this._autoSyncDataOnSave && this._resolvedDataRoot is not null)
            {
                var written = ItemClientDataSync.ApplyOverridesToDataDirectory(this._resolvedDataRoot, snapshot);
                syncedFilesText = this.L($" Synced {written.Count} JSON file(s).", $" Đã đồng bộ {written.Count} file JSON.");
            }

            this._statusIsError = false;
            this._statusMessage = this.L(
                $"Saved item {model.Group}:{model.Number} ({model.NameEn}). Web feed updated.{syncedFilesText}",
                $"Đã lưu vật phẩm {model.Group}:{model.Number} ({model.NameEn}). Dữ liệu web đã cập nhật.{syncedFilesText}");
            this.ToastService.ShowSuccess(this._statusMessage);
            this._isNewItem = false;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving item definition {Group}:{Number}.", model.Group, model.Number);
            this._statusIsError = true;
            var safeMessage = this.SafeErrorMessage(ex);
            this._statusMessage = safeMessage;
            this.ToastService.ShowError(safeMessage);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private void ToggleClass(CharacterClass characterClass, bool isChosen)
    {
        if (isChosen)
        {
            this._newItemClasses.Add(characterClass);
        }
        else
        {
            this._newItemClasses.Remove(characterClass);
        }
    }

    private async Task ResetOverrideAsync()
    {
        if (this._editing is not { } model || this._gameConfiguration is null || this._persistenceContext is null)
        {
            return;
        }

        this._isSaving = true;
        this._statusErrorDetail = null;
        try
        {
            var item = this._gameConfiguration.Items.FirstOrDefault(i => i.Group == model.Group && i.Number == model.Number);
            var original = this._overrides.GetValueOrDefault(model.Key)?.Original;
            if (item is not null && original is not null)
            {
                ItemDefinitionStateStore.RestoreDefinition(item, original, this._gameConfiguration, this._persistenceContext);
                await this._persistenceContext.SaveChangesAsync().ConfigureAwait(true);
                if (this._autoSyncDataOnSave && this._resolvedDataRoot is not null)
                {
                    ItemClientDataSync.ApplyOverridesToDataDirectory(this._resolvedDataRoot, [original]);
                }
            }

            ItemDefinitionStateStore.Remove(model.Group, model.Number);
            this._overrides.Remove(model.Key);
            this._editing = null;
            this._statusIsError = false;
            this._statusMessage = original is not null
                ? this.L("The item has its former values again.", "Vật phẩm đã trở lại các giá trị ban đầu.")
                : this.L(
                    "The web game's own values are removed. The former server values weren't kept for this item, so the server still uses the changed ones.",
                    "Đã xóa phần tùy biến của bản web. Giá trị gốc trên server của vật phẩm này không được lưu lại, nên server vẫn dùng các giá trị đã sửa.");
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error resetting item definition {Group}:{Number}.", model.Group, model.Number);
            this._statusIsError = true;
            this._statusMessage = this.SafeErrorMessage(ex);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private void SyncDataFolder()
    {
        if (this._resolvedDataRoot is null)
        {
            return;
        }

        try
        {
            var written = ItemClientDataSync.ApplyOverridesToDataDirectory(this._resolvedDataRoot, ItemDefinitionStateStore.GetAll());
            this._statusIsError = false;
            this._statusErrorDetail = null;
            var targetName = this.DisplayDataRootName;
            this._statusMessage = this.L(
                $"Synchronized {written.Count} file(s) in {targetName}.",
                $"Đã đồng bộ {written.Count} tệp trong {targetName}.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed syncing item data files.");
            this._statusIsError = true;
            this._statusMessage = this.SafeErrorMessage(ex);
        }
    }
}
