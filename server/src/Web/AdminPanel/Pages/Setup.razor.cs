// <copyright file="Setup.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.IO;

using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Properties;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// The set up page.
/// </summary>
public partial class Setup
{
    private readonly bool _isSharedHost = HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled();

    private DataInitializationState _dataState;

    private bool _includeAccounts = true;

    private bool _isImporting;

    private string? _importMessage;

    private bool _showJsonBackup;

    private bool _showSnapshotBackup = true;

    private string _importMessageCssClass = string.Empty;

    private string? _updateErrorMessage;

    private bool? _cookiePreflightOk;

    private static string L(string en, string vi)
        => string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? vi
            : en;

    private string InitializedSeasonDisplayName
    {
        get
        {
            var descriptor = HNMO.Interfaces.HnmoSeasonInstance.Describe(AdminPanelSeason.Of(this.ServiceProvider));
            return L(descriptor.DisplayName, descriptor.DisplayNameVi);
        }
    }

    /// <summary>Updates the local cookie preflight state (used by embedded/browser preflight probe).</summary>
    /// <param name="cookiesOk">Whether same-origin cookies are working.</param>
    internal void ApplyCookiePreflightResult(bool cookiesOk)
    {
        this._cookiePreflightOk = cookiesOk;
        this.StateHasChanged();
    }

    /// <summary>
    /// Gets or sets a value indicating whether to show the <see cref="Install"/> component.
    /// </summary>
    public bool ShowInstall { get; set; }

    /// <summary>
    /// Gets or sets the setup service.
    /// </summary>
    [Inject]
    public SetupService SetupService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the backup service.
    /// </summary>
    [Inject]
    public IBackupService BackupService { get; set; } = null!;

    /// <summary>
    /// Gets the database snapshot service. It's only available for a real database.
    /// </summary>
    public IDatabaseSnapshotService? SnapshotService { get; private set; }

    /// <summary>
    /// Gets or sets the service provider used to resolve optional database services.
    /// </summary>
    [Inject]
    public IServiceProvider ServiceProvider { get; set; } = null!;

    /// <summary>
    /// Gets or sets the javascript runtime.
    /// </summary>
    [Inject]
    public IJSRuntime JsRuntime { get; set; } = null!;

    /// <summary>
    /// Gets or sets the logger.
    /// </summary>
    [Inject]
    public ILogger<Setup> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && this.ServiceProvider.GetService(typeof(Microsoft.JSInterop.IJSRuntime)) is Microsoft.JSInterop.IJSRuntime js)
        {
            try
            {
                await using var module = await js.InvokeAsync<IJSObjectReference>("import", "./_content/HNMO.Web.AdminPanel/js/setup-preflight.js").ConfigureAwait(true);
                var cookiesEnabled = await module.InvokeAsync<bool?>("areCookiesEnabled").ConfigureAwait(true);
                if (cookiesEnabled.HasValue)
                {
                    this.ApplyCookiePreflightResult(cookiesEnabled.Value);
                }
            }
            catch
            {
                // Ignore in non-browser renderers (bUnit / prerender).
            }
        }
    }

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        this.SnapshotService = this.ServiceProvider.GetService<IDatabaseSnapshotService>();
        return this.LoadDataStateAsync();
    }

    /// <summary>
    /// Reads the selected file to memory, if it isn't too big.
    /// </summary>
    /// <param name="file">The selected file.</param>
    /// <returns>The content of the file.</returns>
    internal static async Task<MemoryStream> ReadFileAsync(IBrowserFile file)
    {
        var maximumSize = BackupLimits.Default.MaximumFileSize;
        if (file.Size > maximumSize)
        {
            throw new BackupLimitException(BackupLimitKind.FileSize, maximumSize);
        }

        // BrowserFileStream doesn't support synchronous reads (which ZipArchive requires),
        // so copy it into a MemoryStream first. Pre-size with file.Size to avoid reallocations.
        var memoryStream = new MemoryStream((int)file.Size);
        await using var browserStream = file.OpenReadStream(maxAllowedSize: maximumSize);
        await browserStream.CopyToAsync(memoryStream).ConfigureAwait(false);
        memoryStream.Position = 0;
        return memoryStream;
    }

    private static string SharedHostNote => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
        ? "Server dùng chung giữ tài khoản và cài đặt chung, không có thế giới nào. Tạo hoặc cài lại thế giới trong trang quản trị của từng Season."
        : "The Shared Host keeps the accounts and the shared settings and has no world. Create or reinstall a world in the admin panel of its season.";

    /// <summary>
    /// Gets the text which says why a file couldn't be imported.
    /// </summary>
    /// <param name="exception">The exception of the import.</param>
    /// <returns>The text in the language of the page.</returns>
    internal static string GetImportFailureText(Exception exception)
    {
        var reason = exception switch
        {
            BackupLimitException { Kind: BackupLimitKind.FileSize } limit => string.Format(Resources.BackupFileTooLarge, limit.Limit / BackupLimits.Megabyte),
            BackupLimitException { Kind: BackupLimitKind.EntryCount } limit => string.Format(Resources.BackupTooManyEntries, limit.Limit),
            BackupLimitException { Kind: BackupLimitKind.EntrySize } limit => string.Format(Resources.BackupEntryTooLarge, limit.EntryName, limit.Limit / BackupLimits.Megabyte),
            BackupLimitException { Kind: BackupLimitKind.TotalSize } limit => string.Format(Resources.BackupUnpackedTooLarge, limit.Limit / BackupLimits.Megabyte),
            BackupEntryException broken => string.Format(Resources.BackupEntryBroken, broken.EntryName, broken.InnerException?.Message),
            _ => exception.Message,
        };

        return $"{Resources.BackupImportFailed} {reason}";
    }

    private async Task LoadDataStateAsync()
    {
        this._dataState = await this.SetupService.GetDataInitializationStateAsync().ConfigureAwait(false);
    }

    private async Task OnInstallationFinishedAsync()
    {
        // We load the state first, so that the page doesn't show the state of the
        // uninitialized database for a moment when it's rendered again.
        await this.LoadDataStateAsync().ConfigureAwait(false);
        this.ShowInstall = false;
    }

    private async Task OnUpdateClickAsync()
    {
        this._updateErrorMessage = null;
        try
        {
            await this.SetupService.InstallUpdatesAsync(default).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error during the update of the database schema.");
            this._updateErrorMessage = string.Format(Resources.UnexpectedErrorCheckLogs, ex.Message);
            return;
        }

        // Before the update, the state could not be determined on the outdated schema.
        await this.LoadDataStateAsync().ConfigureAwait(false);
    }

    private void OnInstallClick()
    {
        this.ShowInstall = true;
    }

    private async Task OnReInstallClickAsync()
    {
        if (await this.JsRuntime.InvokeAsync<bool>("confirm", Resources.ReinstallConfirmation).ConfigureAwait(false))
        {
            this.ShowInstall = true;
        }
    }

    private async Task OnSnapshotFileChangeAsync(InputFileChangeEventArgs e)
    {
        if (this.SnapshotService is not { } snapshotService)
        {
            return;
        }

        this._importMessage = null;
        this._isImporting = true;
        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);

        try
        {
            using var memoryStream = await ReadFileAsync(e.File).ConfigureAwait(false);
            if (await snapshotService.GetRestoreBlockingReasonAsync(memoryStream).ConfigureAwait(false) is { } blockingReason)
            {
                this._importMessage = blockingReason;
                this._importMessageCssClass = "text-danger";
                return;
            }

            await this.SetupService.RestoreDatabaseAsync(() => snapshotService.RestoreSnapshotAsync(memoryStream)).ConfigureAwait(false);
            this._importMessage = Resources.BackupImportSucceeded;
            this._importMessageCssClass = "text-success";
        }
        catch (Exception ex)
        {
            this._importMessage = GetImportFailureText(ex);
            this._importMessageCssClass = "text-danger";
        }
        finally
        {
            this._isImporting = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
        }
    }

    private async Task OnImportFileChangeAsync(InputFileChangeEventArgs e)
    {
        var file = e.File;
        this._importMessage = null;
        this._isImporting = true;
        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);

        try
        {
            using var memoryStream = await ReadFileAsync(file).ConfigureAwait(false);
            if (!this.BackupService.ContainsRestorableData(memoryStream))
            {
                this._importMessage = Resources.SelectedFileIsNoBackup;
                this._importMessageCssClass = "text-danger";
                return;
            }

            this.BackupService.EnsureWithinLimits(memoryStream);
            await this.SetupService.CreateDatabaseAsync(
                () => this.BackupService.RestoreBackupAsync(memoryStream)).ConfigureAwait(false);
            this._importMessage = Resources.BackupImportSucceeded;
            this._importMessageCssClass = "text-success";
        }
        catch (Exception ex)
        {
            this._importMessage = GetImportFailureText(ex);
            this._importMessageCssClass = "text-danger";
        }
        finally
        {
            this._isImporting = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
        }
    }
}
