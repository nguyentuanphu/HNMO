// <copyright file="GoogleNoticeBanner.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Properties;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Displays an actionable dismissible banner to an admin user when their Google Sign-In link or invitation
/// was created or modified by an administrator.
/// </summary>
public partial class GoogleNoticeBanner
{
    private AdminUser? _user;
    private string? _message;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = default!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);

        if (this.ServiceProvider.GetService<CurrentAdminUserService>() is not { } currentUserService)
        {
            return;
        }

        AdminUser? user = null;
        try
        {
            user = await currentUserService.GetCurrentUserAsync().ConfigureAwait(true);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        if (user is null
            || BootstrapAdminUserProvider.IsBootstrapUser(user)
            || !AdminExternalLoginNotice.TryParse(user.ExternalLoginNotice, out var kind, out var maskedEmail, out var actorLoginName, out _))
        {
            return;
        }

        this._user = user;
        this._message = kind switch
        {
            AdminExternalLoginNotice.InvitedKind => string.Format(CultureInfo.CurrentUICulture, Resources.GoogleNoticeInvitedMessage, actorLoginName, maskedEmail),
            AdminExternalLoginNotice.LinkedKind => string.Format(CultureInfo.CurrentUICulture, Resources.GoogleNoticeLinkedMessage, actorLoginName, maskedEmail),
            _ => string.Format(CultureInfo.CurrentUICulture, Resources.GoogleNoticeUnlinkedMessage, actorLoginName, maskedEmail),
        };
    }

    private async Task DismissAsync()
    {
        if (this._user is not { } user)
        {
            return;
        }

        user.ExternalLoginNotice = null;
        if (this.ServiceProvider.GetService<IAdminUserRepository>() is { } repo)
        {
            await repo.UpdateAsync(user).ConfigureAwait(true);
        }

        this._message = null;
    }
}
