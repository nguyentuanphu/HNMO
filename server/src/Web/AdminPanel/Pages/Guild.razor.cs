// <copyright file="Guild.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Page which shows the details of a single guild, including its members.
/// </summary>
public partial class Guild : ComponentBase, IDisposable
{
    private readonly PageLanguage _language = new();

    private GuildListItem? _guild;

    private IReadOnlyList<GuildMemberViewItem> _members = [];

    private bool _isLoading = true;

    private string? _loadError;

    private AdminUserUiPreferencesService? _uiPrefs;

    private string? _currentUserKey;

    private bool _isAdministrator;

    private bool _showAdvancedTools;

    private bool _isDisposed;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    /// <summary>
    /// Gets or sets the persistent identifier of the guild.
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
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private ILogger<Guild> Logger { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        this._isDisposed = true;
        if (this._uiPrefs is not null)
        {
            this._uiPrefs.Changed -= this.OnUiPreferencesChanged;
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        this._uiPrefs = this.ServiceProvider.GetService<AdminUserUiPreferencesService>();
        if (this._uiPrefs is not null)
        {
            this._uiPrefs.Changed += this.OnUiPreferencesChanged;
        }
    }

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync().ConfigureAwait(true);
        await this.RefreshAdvancedToolsPreferenceAsync().ConfigureAwait(true);
        using var loading = this.LoadingService.ShowLoadingIndicator();
        this._isLoading = true;
        this._loadError = null;
        this._guild = null;
        this._members = [];
        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);

        try
        {
            this._guild = await this.GuildService.GetGuildAsync(this.GuildId).ConfigureAwait(true);
            if (this._guild is not null)
            {
                this._members = await this.GuildService.GetGuildMembersAsync(this.GuildId).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to load guild {GuildId}.", this.GuildId);
            this._loadError = L(
                "Could not load this guild. Check the database and try again.",
                "Không thể tải thông tin bang hội này. Vui lòng kiểm tra cơ sở dữ liệu và thử lại.");
        }
        finally
        {
            this._isLoading = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    private async Task RefreshAdvancedToolsPreferenceAsync()
    {
        var authTask = this.AuthenticationStateTask
            ?? this.ServiceProvider.GetService<AuthenticationStateProvider>()?.GetAuthenticationStateAsync();
        if (authTask is null)
        {
            this._currentUserKey = null;
            this._isAdministrator = false;
            this._showAdvancedTools = false;
            return;
        }

        var state = await authTask.ConfigureAwait(true);
        var authorization = this.ServiceProvider.GetService<IAuthorizationService>();
        this._isAdministrator = state.User.Identity?.IsAuthenticated is true
            && authorization is not null
            && (await authorization.AuthorizeAsync(state.User, null, AdminPolicies.Administrator).ConfigureAwait(true)).Succeeded;
        this._currentUserKey = AdminUserUiPreferencesService.ResolveUserKey(state.User);
        this._showAdvancedTools = this._isAdministrator && (this._uiPrefs?.GetShowAdvancedTools(this._currentUserKey) ?? false);
    }

    private void OnUiPreferencesChanged(string userKey)
    {
        if (this._isDisposed || !string.Equals(userKey, this._currentUserKey, StringComparison.Ordinal))
        {
            return;
        }

        this._showAdvancedTools = this._isAdministrator && (this._uiPrefs?.GetShowAdvancedTools(userKey) ?? false);
        try
        {
            _ = this._language.InvokeAsync(this.InvokeAsync, this.StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
            // The circuit was closed before the callback ran.
        }
    }

    private static string L(string en, string vi) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
