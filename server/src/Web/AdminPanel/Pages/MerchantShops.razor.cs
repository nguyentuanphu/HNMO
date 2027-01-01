// <copyright file="MerchantShops.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.QuickGrid;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>The default merchant list and safe detached shop editor.</summary>
public partial class MerchantShops : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly PaginationState _pagination = new() { ItemsPerPage = 12 };
    private List<MerchantShopRow> _rows = new();
    private List<ItemDefinition> _definitions = new();
    private List<CharacterClass> _classes = new();
    private int _maximumInventoryMoney = int.MaxValue;
    private IContext? _context;
    private MerchantShopRow? _selected;
    private MerchantShopRow? _copySource;
    private Guid _copyTarget;
    private ShopDraft? _draft;
    private bool _loading = true;
    private bool _busy;
    private string _search = string.Empty;

    private string _map = string.Empty;
    private string _notice = string.Empty;
    private string _error = string.Empty;

    /// <summary>Gets or sets the existing configuration source.</summary>
    [Inject]
    public IDataSource<GameConfiguration> DataSource { get; set; } = null!;

    /// <summary>Gets or sets the authorized, audited save operation.</summary>
    [Inject]
    public ShopEditorOperations Operations { get; set; } = null!;

    /// <summary>Gets or sets browser confirmations.</summary>
    [Inject]
    public IJSRuntime JavaScript { get; set; } = null!;

    /// <summary>Gets or sets the page logger.</summary>
    [Inject]
    public ILogger<MerchantShops> Logger { get; set; } = null!;

    /// <summary>Gets or sets the navigation manager.</summary>
    [Inject]
    public NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private IEnumerable<string> MapNames => this._rows.SelectMany(r => r.Maps).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);

    private IQueryable<MerchantShopRow> FilteredRows => this._rows.Where(r => this._map.Length == 0 || r.Maps.Contains(this._map, StringComparer.OrdinalIgnoreCase)).Where(r => r.Name.Contains(this._search.Trim(), StringComparison.OrdinalIgnoreCase) || r.Locations.Contains(this._search.Trim(), StringComparison.OrdinalIgnoreCase)).AsQueryable();

    /// <inheritdoc />
    public void Dispose()
    {
        this._stop.Cancel();
        this._stop.Dispose();
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync() => await this.LoadAsync().ConfigureAwait(true);

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        // The old table view (/merchants/legacy, i045): this editor does all it did, so its address opens this page.
        if (HNMO.Web.AdminPanel.Services.AdminNavigationPreferences.NormalizeRoute(this.Navigation.ToBaseRelativePath(this.Navigation.Uri)) == "merchants/legacy")
        {
            this.Navigation.NavigateTo("merchants", replace: true);
        }
    }

    private static string L(string en, string vi)
        => string.Equals(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? vi
            : en;

    private void AutoPlaceDraft(ShopDraft draft)
    {
        var moved = draft.AutoPlaceAll(out var unplaced);
        if (unplaced > 0)
        {
            this._notice = L(
                $"Auto-placed {moved} item(s), but {unplaced} item(s) did not fit in the 8x15 grid and were moved outside it — remove them before saving.",
                $"Đã tự động xếp {moved} vật phẩm, nhưng {unplaced} vật phẩm không vừa khung 8x15 nên đã được dời ra ngoài khung — hãy xóa trước khi lưu.");
            return;
        }

        this._notice = moved > 0
            ? L($"Auto-placed {moved} item(s) inside the 8x15 grid.", $"Đã tự động xếp {moved} vật phẩm gọn trong khung 8x15.")
            : L("All items already fit cleanly inside the 8x15 grid.", "Mọi vật phẩm đã nằm gọn trong khung 8x15.");
    }

    private static string SummaryText(ShopChangeSummary summary) => string.Format(Resources.ShopEditorSummary, summary.Added, summary.Removed, summary.Moved, summary.Updated);

    private static MerchantShopRow MakeRow(MonsterDefinition merchant, IEnumerable<MonsterSpawnArea> spawns)
    {
        var locations = string.Join("; ", spawns.Select(s => $"{s.GameMap?.Name} ({s.GameMap?.Number}) · {s.X1},{s.Y1}" + (s.X1 != s.X2 || s.Y1 != s.Y2 ? $"–{s.X2},{s.Y2}" : string.Empty)));
        var maps = spawns.Select(s => s.GameMap?.Name.ToString()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new MerchantShopRow(merchant, locations.Length > 0 ? locations : Resources.ShopEditorNoSpawn, maps);
    }

    private Task ResetPageAsync() => this._pagination.SetCurrentPageIndexAsync(0);

    private async Task LoadAsync()
    {
        this._loading = true;
        try
        {
            var owner = await this.DataSource.GetOwnerAsync(cancellationToken: this._stop.Token).ConfigureAwait(true);
            this._maximumInventoryMoney = owner.MaximumInventoryMoney;
            this._context = await this.DataSource.GetContextAsync(this._stop.Token).ConfigureAwait(true);
            var spawns = this.DataSource.GetAll<MonsterSpawnArea>().Where(s => s.MonsterDefinition is not null).ToLookup(s => s.MonsterDefinition!.GetId());
            this._rows = this.DataSource.GetAll<MonsterDefinition>().Where(m => m is { ObjectKind: NpcObjectKind.PassiveNpc, MerchantStore: not null })
                .Select(m => MakeRow(m, spawns[m.GetId()]))
                .OrderBy(r => r.Name).ToList();
            this._definitions = this.DataSource.GetAll<ItemDefinition>()
                .Where(i => HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine || !(i.Group == 14 && i.Number is 215 or 216))
                .ToList();
            this._classes = this.DataSource.GetAll<CharacterClass>().ToList();
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException && this._stop.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Could not load the merchant shop editor.");
            this._error = Resources.ShopEditorLoadingFailed;
        }
        finally
        {
            this._loading = false;
        }
    }

    private async Task<bool> MayDiscardAsync() => this._draft?.Summary.HasChanges is not true || await this.JavaScript.InvokeAsync<bool>("window.confirm", Resources.ShopEditorUnsaved).ConfigureAwait(true);

    private async Task OpenAsync(MerchantShopRow row)
    {
        if (this._busy || !await this.MayDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        this._notice = string.Empty;
        this._selected = row;
        this._draft = new ShopDraft(row.Merchant.MerchantStore!);
        this._error = string.Empty;
    }

    private async Task BackAsync()
    {
        if (this._busy || !await this.MayDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        this._draft = null;
        this._selected = null;
    }

    private void BeginCopy(MerchantShopRow source)
    {
        this._copySource = source;
        this._copyTarget = Guid.Empty;
    }

    private async Task CopyAsync()
    {
        var target = this._rows.FirstOrDefault(r => r.Merchant.GetId() == this._copyTarget);
        if (this._copySource is not { } source || target is null || !await this.JavaScript.InvokeAsync<bool>("window.confirm", string.Format(Resources.ShopEditorCopyConfirm, target.Name, source.Count, source.Name)).ConfigureAwait(true))
        {
            return;
        }

        await this.OpenAsync(target).ConfigureAwait(true);
        this._draft!.CopyFrom(source.Merchant.MerchantStore!);
    }

    private async Task DiscardAsync()
    {
        if (this._busy || this._selected is null || !await this.MayDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        this._draft = new ShopDraft(this._selected.Merchant.MerchantStore!);
        this._error = string.Empty;
    }

    private async Task ReloadAsync()
    {
        if (this._busy || this._selected is null || !await this.MayDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        var id = this._selected.Merchant.GetId();
        this._error = string.Empty;
        await this.LoadAsync().ConfigureAwait(true);
        this._selected = this._rows.FirstOrDefault(r => r.Merchant.GetId() == id);
        this._draft = this._selected is { } row ? new ShopDraft(row.Merchant.MerchantStore!) : null;
    }

    private async Task SaveAsync()
    {
        if (this._busy || this._selected is not { } selected || this._draft is not { } draft || !draft.Summary.HasChanges)
        {
            return;
        }

        var slotIssues = draft.InspectSlotIssues();
        if (slotIssues.OutOfBounds.Count > 0 || slotIssues.Overlapping.Count > 0 || !draft.IsValid())
        {
            this._error = slotIssues.OutOfBounds.Count > 0
                ? L(
                    $"Cannot save: {slotIssues.OutOfBounds.Count} item(s) sit outside the 8x15 grid. Remove or move them inside the grid first.",
                    $"Không thể lưu: có {slotIssues.OutOfBounds.Count} vật phẩm nằm ngoài khung 8x15. Hãy xóa hoặc dời vào trong khung trước.")
                : L(
                    "Cannot save: fix overlapping or invalid items before saving.",
                    "Không thể lưu: hãy sửa các vật phẩm bị đè ô hoặc không hợp lệ trước khi lưu.");
            return;
        }

        var candidate = draft.Fork();
        this._busy = true;
        this._error = string.Empty;
        try
        {
            if (!await this.JavaScript.InvokeAsync<bool>("window.confirm", string.Format(Resources.ShopEditorSaveConfirm, SummaryText(candidate.Summary))).ConfigureAwait(true))
            {
                return;
            }

            var summary = await this.Operations.SaveAsync(selected.Merchant.GetId(), candidate, this._stop.Token).ConfigureAwait(true);
            this.ServiceProvider.GetService<IPendingRestartCoordinator>()?.MarkRestartRequired("default", RestartRequiredDomain.MapTerrainOrUpgrade);
            this._notice = string.Format(Resources.ShopEditorSaved, SummaryText(summary));
            await this.LoadAsync().ConfigureAwait(true);
            this._selected = this._rows.FirstOrDefault(r => r.Merchant.GetId() == selected.Merchant.GetId());
            this._draft = this._selected is { } row ? new ShopDraft(row.Merchant.MerchantStore!) : null;
        }
        catch (AdminOperationException ex) when (ex.Kind == AdminOperationErrorKind.Conflict)
        {
            this._error = Resources.ShopEditorConflict;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The merchant shop save could not be confirmed.");
            this._error = Resources.ShopEditorSaveFailed;
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task BeforeNavigateAsync(LocationChangingContext context)
    {
        if (this._busy || !await this.MayDiscardAsync().ConfigureAwait(true))
        {
            context.PreventNavigation();
        }
    }
}
