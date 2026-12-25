// <copyright file="Auction.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;

/// <summary>Admin configuration and inspection page for <see cref="ItemAuctionPlugIn"/>.</summary>
public partial class Auction : ComponentBase
{
    private AuctionConfiguration? _configuration;
    private PlugInSettingsEdit? _edit;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private string _bannedText = string.Empty;
    private List<AuctionRecord> _recent = [];
    private List<AuctionDeliveryRecord> _boundDeliveries = [];

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    private static bool IsVi =>
        string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<AuctionConfiguration>(
                this.PersistenceContextProvider,
                typeof(ItemAuctionPlugIn),
                CancellationToken.None).ConfigureAwait(true);
            this._isActive = isActive;
            this._configuration = saved ?? new AuctionConfiguration();
            this._bannedText = string.Join(Environment.NewLine, this._configuration.BannedItems);
            this._edit = PlugInSettingsEdit.Of(typeof(ItemAuctionPlugIn), saved, isActive, this._configuration);

            await this.RefreshRecentAsync().ConfigureAwait(true);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private static string L(string en, string vi) => IsVi ? vi : en;

    private static string Summary(AuctionConfiguration c) =>
        L(
            $"Fee {c.FeePercent:0.#}%, step {c.MinBidStepPercent}%/{c.MinBidStepAbsolute:N0}, ext {c.LastMinuteExtensionSeconds}s",
            $"Phí {c.FeePercent:0.#}%, bước {c.MinBidStepPercent}%/{c.MinBidStepAbsolute:N0}, gia hạn {c.LastMinuteExtensionSeconds}s");

    private async Task RefreshRecentAsync()
    {
        if (AuctionStoreRegistry.Current is { } store)
        {
            this._recent = (await store.ListRecentAuctionsAsync(50).ConfigureAwait(true)).ToList();
            var pending = await store.ListPendingDeliveriesAsync(100).ConfigureAwait(true);
            this._boundDeliveries = pending
                .Where(d => d.Item.Serial != Guid.Empty && GiftItemRegistry.IsBound(d.Item.Serial))
                .ToList();
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is null || this._edit is null || this._isSaving)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            this._configuration.BannedItems = this._bannedText
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            await this._edit.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, this._configuration, this._isActive).ConfigureAwait(true);
            this.ToastService.ShowSuccess(L("Item auction settings saved.", "Đã lưu cấu hình Đấu giá vật phẩm."));
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
