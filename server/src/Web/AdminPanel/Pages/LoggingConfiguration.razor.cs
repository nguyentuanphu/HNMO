// <copyright file="LoggingConfiguration.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The page which edits the logging configuration of the server.
/// </summary>
public partial class LoggingConfiguration
{
    private LoggingSettings? _settings;
    private string _sectionJson = string.Empty;
    private string? _loadError;
    private string? _saveErrorDetail;
    private bool _showJson;
    private bool _isSaving;

    [Inject]
    private AdminOperationExecutor Executor { get; set; } = null!;

    [Inject]
    private LoggingConfigurationService LoggingConfigurationService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<LoggingConfiguration> Logger { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private bool IsHostComputer =>
        this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext is { } http
        && HostComputerRequest.IsFromHostComputer(http);

    private string DisplayConfigurationFileName =>
        FolderSeatStatus.DisplayNameOf(this.LoggingConfigurationService.FilePath);

    private bool HasFullConfigurationPath =>
        FolderSeatStatus.LooksLikeFullPath(this.LoggingConfigurationService.FilePath);

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private string ScrubErrorMessage(string message) =>
        FolderSeatStatus.ScrubPaths(message, this.LoggingConfigurationService.FilePath);

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);
        if (AdminPanelEnvironment.IsHostingEmbedded)
        {
            await this.LoadAsync().ConfigureAwait(true);
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            this._settings = await this.LoggingConfigurationService.LoadAsync().ConfigureAwait(true);
            this._sectionJson = this._settings.SectionJson;
            this._loadError = null;
            this._saveErrorDetail = null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            this.Logger.LogError(ex, "Couldn't load the logging configuration from {filePath}.", this.LoggingConfigurationService.FilePath);
            this._settings = null;
            this._loadError = this.ScrubErrorMessage(ex.Message);
        }
    }

    private async Task SaveAsync()
    {
        if (this._settings is not { } settings)
        {
            return;
        }

        this._isSaving = true;
        this._saveErrorDetail = null;
        try
        {
            if (this._showJson)
            {
                await this.Executor.ExecuteAsync(
                    AdminRoles.Administrator,
                    "logs_set_configuration",
                    new { fullSection = true },
                    async _ =>
                    {
                        await this.LoggingConfigurationService.SaveSectionAsync(this._sectionJson).ConfigureAwait(false);
                        return true;
                    },
                    default).ConfigureAwait(true);
            }
            else if (settings.Overrides.Any(o => string.IsNullOrWhiteSpace(o.Source))
                     || settings.Overrides.GroupBy(o => o.Source.Trim()).Any(g => g.Count() > 1))
            {
                this.ToastService.ShowError(Resources.LogLevelOverridesInvalid);
                return;
            }
            else
            {
                await this.Executor.ExecuteAsync(
                    AdminRoles.Administrator,
                    "logs_set_level",
                    new { settings.DefaultLevel, settings.Overrides },
                    async _ =>
                    {
                        await this.LoggingConfigurationService.SaveMinimumLevelsAsync(settings.DefaultLevel, settings.Overrides).ConfigureAwait(false);
                        return true;
                    },
                    default).ConfigureAwait(true);
            }

            this.ToastService.ShowSuccess(Resources.LoggingConfigurationSaved);
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (JsonException ex) when (this._showJson)
        {
            this.ToastService.ShowError(string.Format(Resources.LoggingConfigurationInvalidJson, ex.Message));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            this.Logger.LogError(ex, "Couldn't save the logging configuration to {filePath}.", this.LoggingConfigurationService.FilePath);
            var detail = this.ScrubErrorMessage(ex.Message);
            this._saveErrorDetail = this.IsHostComputer && !string.Equals(ex.Message, detail, StringComparison.Ordinal) ? ex.Message : null;
            this.ToastService.ShowError(string.Format(Resources.LoggingConfigurationSaveError, detail));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The audited logging configuration operation failed.");
            this.ToastService.ShowError(Resources.ResourceManager.GetString("AuditUnavailable", Resources.Culture) ?? Resources.UnexpectedErrorOccurred);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
