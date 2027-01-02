// <copyright file="Auction.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>Admin configuration and inspection page for <see cref="ItemAuctionPlugIn"/>.</summary>
public partial class Auction : ComponentBase
{
    private AuctionConfiguration? _configuration;
    private PlugInSettingsEdit? _edit;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private string? _saveError;
    private string _bannedText = string.Empty;
    private List<AuctionRecord> _recent = [];
    private List<DeliveryReviewRow> _reviewDeliveries = [];

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<Auction> Logger { get; set; } = null!;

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
            var auctionsById = this._recent.ToDictionary(a => a.Id, StringComparer.Ordinal);
            var pending = await store.ListPendingDeliveriesAsync(100).ConfigureAwait(true);
            var review = new List<DeliveryReviewRow>();

            using var ctx = this.PersistenceContextProvider.CreateNewContext();
            foreach (var d in pending)
            {
                var isBound = d.Item.Serial != Guid.Empty && GiftItemRegistry.IsBound(d.Item.Serial);
                var isMissing = false;
                if (!isBound)
                {
                    if (d.Item.StorageId == Guid.Empty)
                    {
                        isMissing = true;
                    }
                    else if (d.GiveAttemptedAtUtc is not null)
                    {
                        try
                        {
                            var storage = await ctx.GetByIdAsync<ItemStorage>(d.Item.StorageId).ConfigureAwait(true);
                            isMissing = storage is null || storage.Items.Count == 0;
                        }
                        catch
                        {
                            isMissing = false;
                        }
                    }
                }

                if (!isBound && !isMissing)
                {
                    continue;
                }

                if (!auctionsById.TryGetValue(d.AuctionId, out var auction))
                {
                    auction = await store.GetAuctionAsync(d.AuctionId).ConfigureAwait(true);
                }

                var itemName = IsVi ? d.Item.NameVi : d.Item.NameEn;
                var seller = !string.IsNullOrEmpty(auction?.SellerCharacter)
                    ? $"{auction.SellerCharacter} ({auction.SellerLogin})"
                    : (!string.IsNullOrEmpty(auction?.SellerLogin) ? auction.SellerLogin : d.Item.HeldByLogin);
                var buyer = !string.IsNullOrEmpty(auction?.HighestBidderCharacter)
                    ? $"{auction.HighestBidderCharacter} ({d.RecipientLogin})"
                    : d.RecipientLogin;
                var timeUtc = (d.GiveAttemptedAtUtc ?? d.CreatedAtUtc).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
                review.Add(new DeliveryReviewRow(d.Id, itemName, seller, buyer, timeUtc, isBound));
            }

            this._reviewDeliveries = review;
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is null || this._edit is null || this._isSaving)
        {
            return;
        }

        this._isSaving = true;
        this._saveError = null;
        try
        {
            this._configuration.BannedItems = this._bannedText
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            await this._edit.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, this._configuration, this._isActive).ConfigureAwait(true);
            this.ToastService.ShowSuccess(L("Item auction settings saved.", "Đã lưu cấu hình Đấu giá vật phẩm."));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to save item auction settings.");
            this._saveError = L(
                "Could not save item auction settings. Your changes are still here; please try again.",
                "Không thể lưu cấu hình Đấu giá vật phẩm. Thay đổi của bạn vẫn còn ở đây; vui lòng thử lại.");
            this.ToastService.ShowError(this._saveError);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private sealed record DeliveryReviewRow(string Id, string ItemName, string Seller, string Buyer, string TimeUtc, bool IsBound);
}
