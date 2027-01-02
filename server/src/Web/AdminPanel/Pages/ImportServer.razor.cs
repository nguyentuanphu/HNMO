// <copyright file="ImportServer.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.ServerImporter;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin page for previewing, applying (with backup), and undoing local imports from legacy Season 6 or Season 9 server files and MSSQL databases.
/// </summary>
public partial class ImportServer : ComponentBase
{
    /// <summary>The time zones offered for the server files and for HNMO (IANA ids, which .NET resolves on every platform).</summary>
    private static (string Id, string Name)[] TimeZoneChoices =>
    [
        ("Asia/Ho_Chi_Minh", Properties.Resources.ImportTimeZoneVietnam),
        ("Asia/Bangkok", Properties.Resources.ImportTimeZoneThailand),
        ("Asia/Singapore", Properties.Resources.ImportTimeZoneSingapore),
        ("Asia/Manila", Properties.Resources.ImportTimeZonePhilippines),
        ("Asia/Shanghai", Properties.Resources.ImportTimeZoneChina),
        ("Asia/Seoul", Properties.Resources.ImportTimeZoneKorea),
        ("Asia/Tokyo", Properties.Resources.ImportTimeZoneJapan),
        ("Australia/Perth", "Perth (UTC+8)"),
        ("Australia/Brisbane", "Brisbane (UTC+10)"),
        ("Australia/Sydney", "Sydney / Melbourne (UTC+10/+11)"),
        ("Pacific/Auckland", Properties.Resources.ImportTimeZoneNewZealand),
        ("Etc/UTC", "UTC"),
        ("Europe/London", "London (UTC+0/+1)"),
        ("Europe/Berlin", Properties.Resources.ImportTimeZoneCentralEurope),
        ("Europe/Moscow", "Moscow (UTC+3)"),
        ("America/Sao_Paulo", Properties.Resources.ImportTimeZoneBrazil),
        ("America/New_York", Properties.Resources.ImportTimeZoneUsEast),
        ("America/Los_Angeles", Properties.Resources.ImportTimeZoneUsWest),
    ];

    private readonly LegacyImportOptions _options = new();
    private LegacyImportPreview? _preview;
    private List<LegacyImportBackupSnapshot> _backups = [];
    private string _backupDirectory = string.Empty;
    private bool _isBusy;
    private string? _statusMessage;
    private string? _statusDetail;
    private bool _statusIsError;

    [Inject]
    private IDataSource<GameConfiguration> DataSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IHostSettingsService HostSettingsService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<ImportServer> Logger { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private bool IsHostComputer =>
        this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext is { } http
        && HostComputerRequest.IsFromHostComputer(http);

    /// <summary>
    /// Gets a value indicating whether the logins are in another database than this season's characters. Imported accounts
    /// would only be in this season's, so nobody could sign in with them, and they could take the characters with them later.
    /// </summary>
    private bool HasSeparateAccounts =>
        this.ServiceProvider.GetService<ISharedPersistenceContextProvider>() is { } shared
        && SharedPersistenceResolver.IsSeparateProvider(this.PersistenceContextProvider, shared);

    private string NoAccountImport => this.L(
        "Accounts, characters and guilds can't be imported here, because this season's accounts are in the shared account list. Everything else can be imported.",
        "Không nhập được tài khoản, nhân vật và guild ở đây, vì tài khoản của season này nằm trong danh sách tài khoản chung. Các mục khác vẫn nhập được.");

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (!this.IsHostComputer)
        {
            return;
        }
        var settingsDir = Path.GetDirectoryName(this.HostSettingsService.SettingsFilePath);
        var savePath = this.HostSettingsService.Load().SavePath;
        var baseSaveDir = string.IsNullOrWhiteSpace(savePath)
            || string.Equals(savePath.Trim().Replace('\\', '/'), "../save", StringComparison.OrdinalIgnoreCase)
            ? (settingsDir ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "save")))
            : savePath;
        this._backupDirectory = Path.GetFullPath(Path.Combine(baseSaveDir, "import-backups"));
        this.RefreshBackups();
    }

    private string L(string en, string vi) => IsVi ? vi : en;

    private void RefreshBackups()
    {
        this._backups = LegacyImportBackupSnapshot.ListAll(this._backupDirectory);
    }

    private string ScrubImportError(string message) =>
        FolderSeatStatus.ScrubPaths(
            message,
            this._options.FolderPath,
            this._backupDirectory,
            this.HostSettingsService.SettingsFilePath);

    private void SetStatusError(string rawMessage, bool showToast = false)
    {
        var scrubbed = this.ScrubImportError(rawMessage);
        this._statusIsError = true;
        this._statusMessage = scrubbed;
        this._statusDetail = this.IsHostComputer && !string.Equals(scrubbed, rawMessage, StringComparison.Ordinal)
            ? rawMessage
            : null;
        if (showToast)
        {
            this.ToastService.ShowError(scrubbed);
        }
    }

    private bool RefuseAccountImport()
    {
        if (!this._options.ImportDatabaseEntities || !this.HasSeparateAccounts)
        {
            return false;
        }

        this.SetStatusError(this.NoAccountImport);
        return true;
    }

    private async Task RunDryRunAsync()
    {
        if (!this.IsHostComputer)
        {
            return;
        }

        this._statusMessage = null;
        this._statusDetail = null;
        this._statusIsError = false;

        if (this.RefuseAccountImport())
        {
            return;
        }

        var hasFolder = !string.IsNullOrWhiteSpace(this._options.FolderPath);
        var hasDb = this._options.ImportDatabaseEntities && !string.IsNullOrWhiteSpace(this._options.MssqlConnectionString);
        if (!hasFolder && !hasDb)
        {
            this._statusIsError = true;
            this._statusMessage = this.L(
                "Enter a local server folder path or an MSSQL connection string first.",
                "Vui lòng nhập đường dẫn thư mục server hoặc chuỗi kết nối MSSQL.");
            return;
        }

        if (hasFolder && !Directory.Exists(this._options.FolderPath.Trim()))
        {
            var trimmedFolder = this._options.FolderPath.Trim();
            var folderName = FolderSeatStatus.DisplayNameOf(trimmedFolder);
            this._statusIsError = true;
            this._statusMessage = this.L(
                $"Folder not found: {folderName}",
                $"Không tìm thấy thư mục: {folderName}");
            this._statusDetail = FolderSeatStatus.LooksLikeFullPath(trimmedFolder) ? trimmedFolder : null;
            return;
        }

        this._isBusy = true;
        try
        {
            var config = await this.DataSource.GetOwnerAsync(cancellationToken: default).ConfigureAwait(true);

            // The names of the accounts, characters and guilds there are already, each read in a context of its own
            // with the configuration's items: read in the configuration's context, the characters' items attached a
            // second copy of an item definition it already tracks, and on a database the preview stopped with
            // "The instance of entity type 'ItemDefinition' cannot be tracked".
            List<string> accountNames, characterNames, guildNames;
            using (var accountContext = this.PersistenceContextProvider.CreateNewTypedContext(typeof(Account), true, config))
            {
                var accounts = (await accountContext.GetAsync<Account>(default).ConfigureAwait(true)).ToList();
                accountNames = accounts.Select(a => a.LoginName).ToList();
                characterNames = accounts.SelectMany(a => a.Characters).Select(c => c.Name).ToList();
            }

            using (var guildContext = this.PersistenceContextProvider.CreateNewTypedContext(typeof(HNMO.DataModel.Entities.Guild), true, config))
            {
                var guilds = await guildContext.GetAsync<HNMO.DataModel.Entities.Guild>(default).ConfigureAwait(true);
                guildNames = guilds.Where(g => g.Name != null).Select(g => g.Name!).ToList();
            }

            var dbReader = hasDb ? new MssqlLegacyDatabaseReader() : null;
            this._preview = await LegacyServerImportEngine.BuildDryRunPreviewAsync(
                this._options,
                config,
                dbReader,
                accountNames,
                characterNames,
                guildNames).ConfigureAwait(true);

            this._statusMessage = this.L(
                $"Dry-run complete ({this._preview.DetectedVersion}): {this._preview.TotalMapped} mappable, {this._preview.TotalSkipped} skipped.",
                $"Xem trước hoàn tất ({this._preview.DetectedVersion}): {this._preview.TotalMapped} mục hợp lệ, {this._preview.TotalSkipped} bỏ qua.");
        }
        catch (Exception ex)
        {
            this.SetStatusError(AdminHostError.ForHost(ex, this.Logger, "Dry-run server import failed."), showToast: true);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task ApplyImportAsync()
    {
        if (!this.IsHostComputer || this._preview is null || this.RefuseAccountImport())
        {
            return;
        }

        this._isBusy = true;
        this._statusMessage = null;
        this._statusDetail = null;
        this._statusIsError = false;
        try
        {
            var context = await this.DataSource.GetContextAsync(default).ConfigureAwait(true);
            var config = await this.DataSource.GetOwnerAsync(cancellationToken: default).ConfigureAwait(true);
            var dbReader = this._options.ImportDatabaseEntities && !string.IsNullOrWhiteSpace(this._options.MssqlConnectionString)
                ? new MssqlLegacyDatabaseReader()
                : null;

            var result = await LegacyServerImportEngine.ApplyImportAsync(
                this._options,
                context,
                config,
                this._backupDirectory,
                dbReader).ConfigureAwait(true);

            this.RefreshBackups();
            this._statusMessage = this.L(
                $"Import applied cleanly! Backup '{result.BackupId}' saved. Applied: {result.AppliedCount}, Skipped: {result.SkippedCount}.",
                $"Đã áp dụng nhập thành công! Bản sao lưu '{result.BackupId}' đã lưu. Đã nhập: {result.AppliedCount}, Bỏ qua: {result.SkippedCount}.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        catch (Exception ex)
        {
            this.SetStatusError(AdminHostError.ForHost(ex, this.Logger, "Server import apply failed."), showToast: true);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task UndoBackupAsync(string backupId)
    {
        if (!this.IsHostComputer)
        {
            return;
        }

        this._isBusy = true;
        this._statusMessage = null;
        this._statusDetail = null;
        this._statusIsError = false;
        try
        {
            var context = await this.DataSource.GetContextAsync(default).ConfigureAwait(true);
            var config = await this.DataSource.GetOwnerAsync(cancellationToken: default).ConfigureAwait(true);
            var ok = await LegacyServerImportEngine.UndoBackupAsync(backupId, this._backupDirectory, context, config).ConfigureAwait(true);
            this.RefreshBackups();
            if (ok)
            {
                this._statusMessage = this.L(
                    $"Successfully rolled back backup '{backupId}'.",
                    $"Đã hoàn tác thành công bản sao lưu '{backupId}'.");
                this.ToastService.ShowSuccess(this._statusMessage);
            }
            else
            {
                this._statusIsError = true;
                this._statusMessage = this.L($"Backup '{backupId}' was not found.", $"Không tìm thấy bản sao lưu '{backupId}'.");
            }
        }
        catch (Exception ex)
        {
            this.SetStatusError(AdminHostError.ForHost(ex, this.Logger, $"Undo backup {backupId} failed."), showToast: true);
        }
        finally
        {
            this._isBusy = false;
        }
    }
}
