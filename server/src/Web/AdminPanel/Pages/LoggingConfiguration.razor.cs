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
    // The parts of the server which a host may look for, by the names in the log.
    private static readonly (string Source, string En, string Vi)[] Parts =
    [
        ("HNMO", "Everything of HNMO", "Mọi phần của HNMO"),
        ("HNMO.GameLogic", "The game itself: fights, items, events", "Bản thân game: đánh quái, vật phẩm, sự kiện"),
        ("HNMO.GameServer", "The game servers", "Các server game"),
        ("HNMO.ConnectServer", "The server list", "Danh sách server"),
        ("HNMO.LoginServer", "Signing in", "Đăng nhập"),
        ("HNMO.ChatServer", "Chat between friends", "Trò chuyện bạn bè"),
        ("HNMO.GuildServer", "Guilds", "Hội (Guild)"),
        ("HNMO.Network", "The network", "Mạng"),
        ("HNMO.Network.Connection", "The connection of each player", "Kết nối của từng người chơi"),
        ("HNMO.Persistence", "Loading and saving", "Tải và lưu dữ liệu"),
        ("HNMO.Web", "The admin panel", "Trang quản trị"),
        ("Npgsql", "The database", "Cơ sở dữ liệu"),
        ("Microsoft", "The web server below the admin panel", "Server web của trang quản trị"),
        ("System", "The .NET system below HNMO", "Hệ thống .NET mà HNMO chạy trên đó"),
    ];

    private readonly HashSet<LogLevelOverride> _added = [];
    private LoggingSettings? _settings;
    private string _sectionJson = string.Empty;
    private string? _loadError;
    private string? _saveErrorDetail;
    private bool _showJson;
    private bool _isLoading;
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

    private static RenderFragment LevelOptions => builder =>
    {
        foreach (var level in LoggingConfigurationService.Levels)
        {
            builder.OpenElement(0, "option");
            builder.AddAttribute(1, "value", level);
            builder.AddContent(2, LevelName(level));
            builder.CloseElement();
        }
    };

    private static string LevelName(string level) => level switch
    {
        "Verbose" => L("Every single step (a lot)", "Từng bước nhỏ (rất nhiều)"),
        "Debug" => L("Details for finding a fault", "Chi tiết để tìm lỗi"),
        "Information" => L("Normal: what happens", "Bình thường: những gì xảy ra"),
        "Warning" => L("Only warnings and errors", "Chỉ cảnh báo và lỗi"),
        "Error" => L("Only errors", "Chỉ lỗi"),
        "Fatal" => L("Only what stops the server", "Chỉ lỗi làm dừng server"),
        _ => level,
    };

    private static string PartName(string source) =>
        Parts.FirstOrDefault(p => p.Source.Equals(source.Trim(), StringComparison.Ordinal)) is { Source: not null } part ? L(part.En, part.Vi) : source;

    private static string RowTitle(LogLevelOverride part) => string.IsNullOrWhiteSpace(part.Source)
        ? L("New part: choose which one", "Phần mới: hãy chọn")
        : $"{PartName(part.Source)}: {LevelName(part.Level)}";

    private static string Summary(LoggingSettings settings)
    {
        var detailed = settings.Overrides.Where(o => IsDetailed(o.Level) && !string.IsNullOrWhiteSpace(o.Source)).Select(o => PartName(o.Source)).ToList();
        if (IsDetailed(settings.DefaultLevel))
        {
            detailed.Add(L("everything which isn't in the list", "mọi phần không có trong danh sách"));
        }

        return detailed.Count == 0
            ? L("The log is at a normal size: no part writes extra details.", "Nhật ký ở mức bình thường: không phần nào ghi thêm chi tiết.")
            : string.Format(L("These write extra details and can fill the disk: {0}. Set them back when the fault is found.", "Các phần sau đang ghi thêm chi tiết và có thể làm đầy ổ đĩa: {0}. Hãy đặt lại khi đã tìm ra lỗi."), string.Join("; ", detailed));
    }

    private static bool IsDetailed(string level) => level is "Verbose" or "Debug";

    private void AddPart()
    {
        var part = new LogLevelOverride();
        this._settings!.Overrides.Add(part);
        this._added.Add(part);
    }

    // What wasn't saved in one view would be lost or overwritten by the other one: each starts from the file.
    private async Task SwitchViewAsync()
    {
        if (this._isLoading || this._isSaving)
        {
            return;
        }

        var nextShowJson = !this._showJson;
        await this.LoadAsync().ConfigureAwait(true);
        if (this._loadError is null && this._settings is not null)
        {
            this._showJson = nextShowJson;
        }
    }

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
        this._isLoading = true;
        try
        {
            this._settings = await this.LoggingConfigurationService.LoadAsync().ConfigureAwait(true);
            this._sectionJson = this._settings.SectionJson;
            this._loadError = null;
            this._saveErrorDetail = null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            this.Logger.LogError(ex, "Could not load logging configuration.");
            this._settings = null;
            this._loadError = this.ScrubErrorMessage(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        if (this._isSaving || this._isLoading || this._settings is not { } settings)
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
            this.ServiceProvider.GetService<IPendingRestartCoordinator>()?.MarkRestartRequired("default", RestartRequiredDomain.NetworkPortsOrDatabase);
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (JsonException ex) when (this._showJson)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(
                ex,
                this.Logger,
                "Invalid logging configuration JSON",
                "The JSON is invalid. Check the formatting and try again.",
                "JSON không hợp lệ. Vui lòng kiểm tra lại định dạng và thử lại."));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            this.Logger.LogError(ex, "Couldn't save the logging configuration to {filePath}.", this.LoggingConfigurationService.FilePath);
            var detail = this.ScrubErrorMessage(ex.Message);
            this._saveErrorDetail = this.IsHostComputer && !string.Equals(ex.Message, detail, StringComparison.Ordinal) ? ex.Message : null;
            this.ToastService.ShowError(string.Format(Resources.LoggingConfigurationSaveError, detail));
        }
        catch (Exception ex) when (ex is AdminOperationException or System.ComponentModel.DataAnnotations.ValidationException or HNMO.Interfaces.IHostVisibleException)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "LoggingConfiguration.SaveAsync failed"));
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
