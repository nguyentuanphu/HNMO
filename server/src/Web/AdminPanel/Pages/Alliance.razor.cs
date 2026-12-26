// <copyright file="Alliance.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Page which shows the guilds of an alliance.
/// </summary>
public partial class Alliance : ComponentBase
{
    private AllianceDetails? _alliance;

    private bool _isLoading = true;

    private string? _loadError;

    /// <summary>
    /// Gets or sets the persistent identifier of any guild in the alliance.
    /// </summary>
    [Parameter]
    public Guid GuildId { get; set; }

    /// <summary>
    /// Gets or sets the guild service.
    /// </summary>
    [Inject]
    public IGuildService GuildService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the loading overlay service.
    /// </summary>
    [Inject]
    public LoadingOverlayService LoadingService { get; set; } = null!;

    [Inject]
    private ILogger<Alliance> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync().ConfigureAwait(true);
        using var loading = this.LoadingService.ShowLoadingIndicator();
        this._isLoading = true;
        this._loadError = null;
        this._alliance = null;
        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);

        try
        {
            this._alliance = await this.GuildService.GetAllianceAsync(this.GuildId).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to load alliance {GuildId}.", this.GuildId);
            this._loadError = L(
                "Could not load this alliance. Check the database and try again.",
                "Không thể tải thông tin liên minh này. Vui lòng kiểm tra cơ sở dữ liệu và thử lại.");
        }
        finally
        {
            this._isLoading = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    private static string L(string en, string vi) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
