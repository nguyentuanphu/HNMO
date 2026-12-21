// <copyright file="CreateHostAccount.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// First-run AdminPanel page for creating the initial Administrator account on the host computer.
/// Replaces the removed Bridge <c>/control</c> setup form.
/// </summary>
public partial class CreateHostAccount : IAsyncDisposable
{
    private const string ScriptPath = "./_content/HNMO.Web.AdminPanel/js/createHostAccount.js";

    private bool _isVi;
    private bool _isFromAfar;
    private bool _redirecting;
    private string _localCreateUrl = "http://127.0.0.1:8095/create-host-account";
    private IJSObjectReference? _module;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private IHttpContextAccessor HttpContextAccessor { get; set; } = null!;

    [Inject]
    private AdminUserAvailabilityService UserAvailability { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    [Inject]
    private ILogger<CreateHostAccount> Logger { get; set; } = null!;

    private Operations.AdminAuditSettings? AuditSettings => this.ServiceProvider.GetService<Operations.AdminAuditSettings>();

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);
        this._isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

        if (this.AuditSettings?.IsDemo is true)
        {
            this._redirecting = true;
            this.NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        var saveDir = HostAccountReadyMarker.ResolveSaveDir(this.ServiceProvider);
        if (HostAccountReadyMarker.IsReady(saveDir))
        {
            this._redirecting = true;
            this.NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        var firstHostService = this.ServiceProvider.GetService<FirstHostAccountService>();
        if (firstHostService is not null)
        {
            var state = await firstHostService.GetStateAsync().ConfigureAwait(true);
            if (state.DatabaseReady && !state.NeedsFirstAccount)
            {
                // 1.0.7 -> 1.0.8 upgrade: only write marker once DB confirms an existing account (never from AnyUserExistsAsync contention).
                HostAccountReadyMarker.EnsureWrittenIfMissing(saveDir, this.Logger);
                this._redirecting = true;
                this.NavigationManager.NavigateTo("/login", replace: true);
                return;
            }
        }
        else if (await this.UserAvailability.AnyUserExistsAsync().ConfigureAwait(true))
        {
            // Fallback without FirstHostAccountService: redirect to /login without writing the persistent ready marker.
            this._redirecting = true;
            this.NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        var settingsPath = HostAccountReadyMarker.ResolveSettingsPath(this.ServiceProvider);
        var adminPort = HostSettingsStore.TryLoad(settingsPath)?.GetPrimaryAdminPort() ?? 8095;
        this._localCreateUrl = $"http://127.0.0.1:{adminPort}/create-host-account";

        var currentHttp = this.HttpContextAccessor.HttpContext;
        this._isFromAfar = !HostComputerRequest.IsFromHostComputer(currentHttp)
            || (currentHttp is not null && WebsitePrefixMiddleware.IsThroughWebsite(currentHttp.Request));
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(true);
        if (firstRender && !this._isFromAfar && !this._redirecting)
        {
            this._module = await this.JsRuntime
                .InvokeAsync<IJSObjectReference>("import", ScriptPath)
                .ConfigureAwait(true);
            await this._module.InvokeVoidAsync("initCreateHostAccount").ConfigureAwait(true);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (this._module is { } module)
        {
            this._module = null;
            try
            {
                await module.DisposeAsync().ConfigureAwait(false);
            }
            catch (JSDisconnectedException)
            {
            }
        }

        GC.SuppressFinalize(this);
    }
}
