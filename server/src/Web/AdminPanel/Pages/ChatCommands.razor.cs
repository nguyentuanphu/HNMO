// <copyright file="ChatCommands.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Code-behind for the <see cref="ChatCommands"/> page.
/// </summary>
public partial class ChatCommands
{
    [Inject]
    private ChatCommandController ChatCommandController { get; set; } = null!;

    [Inject]
    private AdminPolicyGuard PolicyGuard { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    private async Task SetActiveAsync(ChatCommandViewItem item, bool isActive)
    {
        if (await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            await this.ChatCommandController.SetActiveAsync(item, isActive).ConfigureAwait(true);
        }
    }

    private async Task ShowConfigurationAsync(ChatCommandViewItem item)
    {
        if (await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            await this.ChatCommandController.ShowConfigurationAsync(item).ConfigureAwait(true);
        }
    }

    private async Task<bool> EnsureAdministratorAsync()
    {
        // The page is open to every role, but it activates plug-ins and edits their configuration.
        if (await this.PolicyGuard.IsAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true))
        {
            return true;
        }

        this.ToastService.ShowError("The operation is not allowed for this caller.");
        return false;
    }

    private void OnStatusSelected(ChangeEventArgs args)
    {
        this.ChatCommandController.StatusFilter = args.Value is string value && Enum.TryParse<CharacterStatus>(value, out var status)
            ? status
            : null;
    }
}
