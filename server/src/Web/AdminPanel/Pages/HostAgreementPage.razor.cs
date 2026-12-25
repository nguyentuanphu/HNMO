// <copyright file="HostAgreementPage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

/// <summary>
/// Asks the host of a server that existed before the current agreement to accept it, once for the server and all its seasons.
/// </summary>
public partial class HostAgreementPage
{
    // The language is taken once: what is recorded is the text that was shown.
    private readonly HostAgreementText _text = HostAgreement.Text(HostAgreement.CurrentLanguage);

    private bool _isOpened;
    private bool _isTicked;
    private bool _isBusy;
    private string? _error;

    /// <summary>Gets or sets the page the host wanted.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "returnUrl")]
    public string? ReturnUrl { get; set; }

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    private bool IsVi => this._text.Language == HostAgreement.Vietnamese;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        if (this.Services.GetService<HostAgreementService>()?.Current is not null)
        {
            // Accepted already, here or in another season's panel.
            this.NavigationManager.NavigateTo(this.SafeReturnUrl(), replace: true);
        }
    }

    /// <summary>Gets what the host reads as long as the text wasn't opened.</summary>
    /// <param name="isVi">Whether in Vietnamese.</param>
    /// <returns>The text.</returns>
    internal static string OpenFirstText(bool isVi) => isVi
        ? "Hãy bấm vào tiêu đề bản cam kết để mở và đọc trước, sau đó bạn mới đánh dấu được ô này."
        : "Click the title of the agreement to open and read it first; then you can tick this box.";

    private async Task AcceptAsync()
    {
        if (this._isBusy)
        {
            return;
        }

        this._error = null;
        if (!this._isOpened)
        {
            this._error = OpenFirstText(this.IsVi);
            return;
        }

        if (!this._isTicked)
        {
            this._error = this.IsVi ? "Hãy đọc bản cam kết và tích vào ô bên dưới trước." : "Read the agreement and tick the box below it first.";
            return;
        }

        this._isBusy = true;
        try
        {
            var user = this.AuthenticationStateTask is { } stateTask ? (await stateTask.ConfigureAwait(true)).User : null;
            var service = this.Services.GetRequiredService<HostAgreementService>();
            if (user?.IsInRole(HNMO.Persistence.AdminAuth.AdminRoles.Administrator) is not true)
            {
                // Signed out or demoted meanwhile: the page itself leads to the sign-in.
                this.NavigationManager.NavigateTo("login", forceLoad: true);
                return;
            }

            if (service.Current is null)
            {
                // If it can't be written now, the panel opens all the same and says so on every page.
                service.Record(this._text.Language, HostAgreementVia.Update, user.Identity?.Name ?? string.Empty, this._isOpened);
            }

            this.NavigationManager.NavigateTo(this.SafeReturnUrl(), forceLoad: true);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task SignOutAsync()
    {
        await using (var module = await this.JsRuntime.InvokeAsync<IJSObjectReference>("import", AdminAuthenticationDefaults.AuthScriptPath).ConfigureAwait(true))
        {
            await module.InvokeVoidAsync("signOut").ConfigureAwait(true);
        }

        this.NavigationManager.NavigateTo(AdminAuthenticationDefaults.LoginPath.TrimStart('/'), forceLoad: true);
    }

    private string SafeReturnUrl()
    {
        var url = ReturnUrlValidator.GetSafeReturnUrl(this.ReturnUrl, this.NavigationManager.BaseUri);
        return url.StartsWith(HostAgreementService.PagePath.TrimStart('/'), StringComparison.OrdinalIgnoreCase) ? string.Empty : url;
    }
}
