// <copyright file="HostProfile.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

/// <summary>
/// The host profile: what players see about the server (stored in the Game name plug-in, which the website already
/// reads) and what stays private (the host account's e-mail, the public address).
/// </summary>
public partial class HostProfile : ComponentBase
{
    private readonly List<string> _errors = [];
    private GameNameConfiguration? _brand;
    private AdminUser? _user;
    private string _email = string.Empty;
    private string? _emailError;
    private string _publicAddress = string.Empty;
    private string _gameAddress = string.Empty;
    private int _gameAddressRefreshSeconds = 300;
    private bool _isLoading = true;
    private bool _saving;

    [Inject]
    private IPersistenceContextProvider ContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private CurrentAdminUserService CurrentUser { get; set; } = null!;

    [Inject]
    private UserManager<AdminUser> UserManager { get; set; } = null!;

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<HostProfile> Logger { get; set; } = null!;

    /// <summary>
    /// Checks the public fields the same way the website does.
    /// </summary>
    /// <param name="configuration">The brand settings.</param>
    /// <returns>The messages; empty when everything is fine.</returns>
    internal static IReadOnlyList<string> Validate(GameNameConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(configuration, new ValidationContext(configuration), results, validateAllProperties: true);
        var messages = results.Select(r => r.ErrorMessage ?? string.Empty).Where(m => m.Length > 0).ToList();
        if (configuration.DiscordLink.Trim().Length > 0 && WebsiteBrand.FromConfiguration(configuration).DiscordLink is null)
        {
            messages.Add(L("The Discord link must be an HTTPS address.", "Liên kết Discord phải là địa chỉ HTTPS."));
        }

        ValidateHttpsLink(configuration.ZaloLink, L("The Zalo link must be an HTTPS address.", "Liên kết Zalo phải là địa chỉ HTTPS."), messages);
        ValidateHttpsLink(configuration.FacebookLink, L("The Facebook link must be an HTTPS address.", "Liên kết Facebook phải là địa chỉ HTTPS."), messages);

        return messages;
    }

    private static void ValidateHttpsLink(string? value, string errorMessage, List<string> messages)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            messages.Add(errorMessage);
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            var settings = this.SettingsService.Load();
            this._publicAddress = settings.PublicAddress;
            this._gameAddress = settings.GameAddress?.Trim() ?? string.Empty;
            this._gameAddressRefreshSeconds = settings.GameAddressRefreshSeconds;
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this.ContextProvider, typeof(GameNamePlugIn), default).ConfigureAwait(true);
            this._brand = isActive || saved is null ? Clone(saved ?? new GameNameConfiguration()) : null;
            this._user = await this.CurrentUser.GetCurrentUserAsync().ConfigureAwait(true);
            if (this._user is { } user && BootstrapAdminUserProvider.IsBootstrapUser(user))
            {
                this._user = null;
            }

            this._email = this._user?.Email ?? string.Empty;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.Text.Json.JsonException)
        {
            this.Logger.LogError(ex, "The host profile could not be loaded.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static GameNameConfiguration Clone(GameNameConfiguration source) =>
        System.Text.Json.JsonSerializer.Deserialize<GameNameConfiguration>(System.Text.Json.JsonSerializer.Serialize(source)) ?? new GameNameConfiguration();

    private async Task SaveAsync()
    {
        if (this._brand is not { } brand || this._saving)
        {
            return;
        }

        brand.Name = brand.Name.Trim();
        brand.ShortDescription = brand.ShortDescription.Trim();
        brand.WebsiteLink = brand.WebsiteLink.Trim();
        brand.DiscordLink = brand.DiscordLink.Trim();
        brand.ZaloLink = brand.ZaloLink.Trim();
        brand.FacebookLink = brand.FacebookLink.Trim();
        brand.LogoUrl = brand.LogoUrl.Trim();
        brand.AccentColor = brand.AccentColor.Trim();
        brand.BackgroundColor = brand.BackgroundColor.Trim();
        brand.PanelColor = brand.PanelColor.Trim();
        brand.TextColor = brand.TextColor.Trim();
        this._errors.Clear();
        this._errors.AddRange(Validate(brand));
        if (this._errors.Count > 0)
        {
            return;
        }

        this._saving = true;
        try
        {
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(brand, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(GameNamePlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, brand, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, brand, json, true, token, default).ConfigureAwait(true);
            }

            this.ToastService.ShowSuccess(L("Saved. The website shows it within a minute.", "Đã lưu. Website sẽ hiện trong vòng một phút."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._saving = false;
        }
    }

    private async Task SaveEmailAsync()
    {
        if (this._user is not { } user || this._saving)
        {
            return;
        }

        var email = this._email.Trim();
        this._emailError = FirstHostAccountService.IsValidEmail(email) ? null : L("That doesn't look like an e-mail address.", "Đây không giống địa chỉ e-mail.");
        if (this._emailError is not null)
        {
            return;
        }

        this._saving = true;
        try
        {
            user.Email = email;
            var result = await this.UserManager.UpdateAsync(user).ConfigureAwait(true);
            if (result.Succeeded)
            {
                this.ToastService.ShowSuccess(L("E-mail saved.", "Đã lưu e-mail."));
            }
            else
            {
                this._emailError = string.Join(' ', result.Errors.Select(e => e.Description));
            }
        }
        finally
        {
            this._saving = false;
        }
    }
}
