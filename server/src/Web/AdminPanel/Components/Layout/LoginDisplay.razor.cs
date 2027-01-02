// <copyright file="LoginDisplay.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.Layout;

using System.Globalization;
using HNMO.Network.Analyzer;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;

/// <summary>
/// The admin profile menu at the top right: the signed in user, the pages of the
/// "Host Profile" menu group this person may open, and sign out.
/// </summary>
public partial class LoginDisplay : IAsyncDisposable
{
    /// <summary>The menu groups whose pages the profile menu lists.</summary>
    internal static readonly string[] ProfileGroupIds =
    [
        "identity-website",
        "connection-server",
        "payments-vip",
        "team-access",
    ];

    private IJSObjectReference? _authModule;

    private bool _open;

    private IReadOnlyList<ProfileSection> _sections = [];

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private AdminAuthenticationStateProvider AuthenticationStateProvider { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    private IReadOnlyList<ProfileSection> Sections => this._sections;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        this.NavigationManager.LocationChanged -= this.OnLocationChanged;
        if (this._authModule is { } module)
        {
            this._authModule = null;
            try
            {
                await module.DisposeAsync().ConfigureAwait(false);
            }
            catch (JSDisconnectedException)
            {
                // The circuit is already gone.
            }
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Groups the profile pages under the four split host groups (Identity &amp; Website, Connection &amp; Server,
    /// Payments &amp; VIP, Team &amp; Access), leaving out the pages <paramref name="isVisible"/> rejects.
    /// </summary>
    /// <param name="isVisible">Whether a page is shown to this person.</param>
    /// <returns>The non-empty sections in menu order.</returns>
    internal static IReadOnlyList<ProfileSection> BuildSections(Func<AdminNavEntry, bool> isVisible)
    {
        var sections = new List<ProfileSection>();
        foreach (var groupId in ProfileGroupIds)
        {
            var group = AdminNavCatalog.Groups.FirstOrDefault(g => g.Id == groupId);
            if (group is null)
            {
                continue;
            }

            var entries = group.Entries.Where(isVisible).ToList();
            if (entries.Count > 0)
            {
                sections.Add(new ProfileSection(group.LocalizedName, entries));
            }
        }

        return sections;
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);
        this.NavigationManager.LocationChanged += this.OnLocationChanged;
        var allowed = (IReadOnlySet<string>)new HashSet<string>();
        if (this.AuthenticationStateTask is { } stateTask
            && this.ServiceProvider.GetService(typeof(IAuthorizationService)) is IAuthorizationService authorization)
        {
            var state = await stateTask.ConfigureAwait(true);
            allowed = await AdminNavAccess.AllowedPoliciesAsync(authorization, state.User).ConfigureAwait(true);
        }

        var analyzer = this.ServiceProvider.GetService(typeof(IPacketCaptureService)) is not null;
        this._sections = BuildSections(e => AdminNavAccess.CanOpen(e.Route, allowed) && AdminNavAccess.ExistsHere(e.Route, analyzer));
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(true);
        if (firstRender)
        {
            this._authModule = await this.JsRuntime
                .InvokeAsync<IJSObjectReference>("import", AdminAuthenticationDefaults.AuthScriptPath)
                .ConfigureAwait(true);
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private void ToggleMenu() => this._open = !this._open;

    private void Close() => this._open = false;

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        if (this._open)
        {
            this._open = false;
            _ = this.InvokeAsync(this.StateHasChanged);
        }
    }

    /// <summary>
    /// Sends the user to the page where it can create the first user.
    /// </summary>
    /// <remarks>
    /// As long as no user exists, the panel is reachable without a login. There is no own account
    /// to manage then, so the account security page would be empty - creating a user is what
    /// actually needs to happen.
    /// </remarks>
    private void OpenUserCreation()
    {
        this.NavigationManager.NavigateTo(AdminUsers.CreateUserUrl);
    }

    private async Task LogoutAsync()
    {
        if (this._authModule is { } module)
        {
            await module.InvokeVoidAsync("signOut").ConfigureAwait(true);
        }

        this.AuthenticationStateProvider.NotifySignedOut();
        this.NavigationManager.NavigateTo(AdminAuthenticationDefaults.LoginPath.TrimStart('/'));
    }
}

/// <summary>One sub-heading of the profile menu with its pages.</summary>
/// <param name="Name">The localized sub-heading.</param>
/// <param name="Entries">The pages shown under it.</param>
internal sealed record ProfileSection(string Name, IReadOnlyList<AdminNavEntry> Entries);
