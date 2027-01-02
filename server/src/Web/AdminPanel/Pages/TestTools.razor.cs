// <copyright file="TestTools.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Test tools page (C5): bulk test/GM accounts, simulated bots, one-time password list, and safe cleanup.
/// </summary>
public partial class TestTools : ComponentBase
{
    private readonly List<GeneratedTestCredential> _lastCredentials = [];
    private TestToolsService? _service;
    private string _accPrefix = "qatest";
    private int _accCount = 10;
    private TestAccountPreset _accPreset = TestAccountPreset.Lv400StarterKit;
    private string _gmPrefix = "qagm";
    private int _gmCount = 2;
    private TestGmRights _gmRights = TestGmRights.GameMaster;
    private int _botCount = 25;
    private byte _botMap;
    private TestBotBehaviour _botBehaviour = TestBotBehaviour.Wander;
    private bool _confirmDelete;
    private string? _message;
    private bool _isHostComputer;
    private string _devQaGameUrl = string.Empty;
    private int _speedMultiplier = TestModeSpeedController.OffMultiplier;
    private bool _fastClickToMove;
    private TestModeSpeedSnapshot _speedSnapshot = TestModeSpeedController.Default.GetSnapshot();
    private IReadOnlyList<TestModeSpeedAuditEntry> _speedAudit = [];

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    private ILogger<TestTools> Logger =>
        this.Services.GetService<ILogger<TestTools>>() ?? NullLogger<TestTools>.Instance;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        var httpContext = this.Services.GetService<IHttpContextAccessor>()?.HttpContext;
        this._isHostComputer = httpContext is not null
            && HostComputerRequest.IsFromHostComputer(httpContext)
            && !WebsitePrefixMiddleware.IsThroughWebsite(httpContext.Request);
        this._devQaGameUrl = DevQaGameUrl(httpContext?.Request.Host.Host);
        this.RefreshSpeedState();

        var persistence = this.Services.GetService<IPersistenceContextProvider>();
        if (persistence is not null)
        {
            this._service = new TestToolsService(persistence, this.Services.GetService<GameConfiguration>(), sharedPersistence: this.Services.GetService<ISharedPersistenceContextProvider>(), configurationSource: this.Services.GetService<IDataSource<GameConfiguration>>());
        }
    }

    /// <summary>
    /// Gets the address of the web game with the Dev/QA panel requested. The web game has its own port, so a path alone would stay on the admin panel.
    /// </summary>
    /// <param name="host">The host name the admin panel was opened with.</param>
    /// <returns>The address.</returns>
    internal static string DevQaGameUrl(string? host) =>
        $"http://{(string.IsNullOrEmpty(host) ? "localhost" : host)}:{HostSetupEndpoints.ResolveWebGamePort()}/index.html?devqa=1";

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task CreateTestAccountsAsync()
    {
        if (this._service is null)
        {
            return;
        }

        try
        {
            var list = await this._service.CreateTestAccountsAsync(this._accPrefix, this._accCount, this._accPreset).ConfigureAwait(true);
            this._lastCredentials.Clear();
            this._lastCredentials.AddRange(list);
            this._message = L($"Created {list.Count} test account(s).", $"Đã tạo {list.Count} tài khoản thử.");
        }
        catch (Exception ex)
        {
            this._message = AdminHostError.ForHost(ex, this.Logger, "TestTools.CreateTestAccountsAsync failed");
        }
    }

    private async Task CreateGmAccountsAsync()
    {
        if (this._service is null)
        {
            return;
        }

        try
        {
            var list = await this._service.CreateGmAccountsAsync(this._gmPrefix, this._gmCount, this._gmRights).ConfigureAwait(true);
            this._lastCredentials.Clear();
            this._lastCredentials.AddRange(list);
            this._message = L($"Created {list.Count} GM account(s).", $"Đã tạo {list.Count} tài khoản GM.");
        }
        catch (Exception ex)
        {
            this._message = AdminHostError.ForHost(ex, this.Logger, "TestTools.CreateGmAccountsAsync failed");
        }
    }

    private void StartBots()
    {
        if (this._service is null)
        {
            return;
        }

        if (HNMO.GameLogic.Bots.BotLimit.IsLimited)
        {
            this._message = L("Link an HNMO account first (page Host profile).", "Hãy liên kết tài khoản HNMO trước (trang Hồ sơ server).");
            return;
        }

        try
        {
            var count = this._service.StartBots(this._botCount, [this._botMap], this._botBehaviour);
            this._message = L($"Started {count} bot(s).", $"Đã bật {count} bot.");
        }
        catch (Exception ex)
        {
            this._message = AdminHostError.ForHost(ex, this.Logger, "TestTools.StartBots failed");
        }
    }

    private void StopBots()
    {
        if (this._service is null)
        {
            return;
        }

        try
        {
            var stopped = this._service.StopAllBots();
            this._message = L($"Stopped {stopped} bot(s).", $"Đã dừng {stopped} bot.");
        }
        catch (Exception ex)
        {
            this._message = AdminHostError.ForHost(ex, this.Logger, "TestTools.StopBots failed");
        }
    }

    private async Task DeleteAllAsync()
    {
        this._confirmDelete = false;
        if (this._service is null)
        {
            return;
        }

        try
        {
            var deleted = await this._service.DeleteAllTestDataAsync().ConfigureAwait(true);
            this._lastCredentials.Clear();
            this.RefreshSpeedState();
            this._message = L($"Deleted {deleted} test account(s) and stopped all bots.", $"Đã xoá {deleted} tài khoản thử và dừng toàn bộ bot.");
        }
        catch (Exception ex)
        {
            this._message = AdminHostError.ForHost(ex, this.Logger, "TestTools.DeleteAllAsync failed");
        }
    }

    private static string ActionLabel(string action) => action switch
    {
        "update" => L("changed", "thay đổi"),
        "use" => L("used", "đã dùng"),
        _ => L("refused", "từ chối"),
    };

    private void SelectSpeedPreset(int multiplier)
    {
        this._speedMultiplier = multiplier;
    }

    private void ApplyTestSpeed()
    {
        if (this._service is null)
        {
            return;
        }

        if (this._speedMultiplier != TestModeSpeedController.OffMultiplier
            && (this._speedMultiplier < TestModeSpeedController.MinMultiplier || this._speedMultiplier > TestModeSpeedController.MaxMultiplier))
        {
            this._message = L("Speed multiplier must be 1 (off) or between 2 and 100.", "Hệ số tốc độ phải là 1 (tắt) hoặc từ 2 đến 100.");
            return;
        }

        try
        {
            this._speedSnapshot = this._service.SetTestSpeed(this._speedMultiplier, this._fastClickToMove, this._isHostComputer, "host-panel");
            this.RefreshSpeedState();
            this._message = L(
                $"Test speed updated: {this._speedSnapshot.SpeedMultiplier}x, fast click-to-move {(this._speedSnapshot.FastClickToMove ? "ON" : "OFF")}.",
                $"Đã cập nhật tốc độ thử: {this._speedSnapshot.SpeedMultiplier}x, nhấp nhanh {(this._speedSnapshot.FastClickToMove ? "BẬT" : "TẮT")}.");
        }
        catch (Exception ex)
        {
            this._message = AdminHostError.ForHost(ex, this.Logger, "TestTools.ApplyTestSpeed failed");
        }
    }

    private void ResetTestSpeed()
    {
        if (this._service is null)
        {
            return;
        }

        try
        {
            this._speedSnapshot = this._service.ResetTestSpeed(this._isHostComputer, "host-panel");
            this.RefreshSpeedState();
            this._message = L("Test speed reset to 1x and fast click-to-move turned off.", "Đã đặt lại tốc độ thử về 1x và tắt nhấp nhanh.");
        }
        catch (Exception ex)
        {
            this._message = AdminHostError.ForHost(ex, this.Logger, "TestTools.ResetTestSpeed failed");
        }
    }

    private void RefreshSpeedState()
    {
        this._speedSnapshot = TestModeSpeedController.Default.GetSnapshot();
        this._speedMultiplier = this._speedSnapshot.SpeedMultiplier;
        this._fastClickToMove = this._speedSnapshot.FastClickToMove;
        this._speedAudit = TestModeSpeedController.Default.GetAuditEntries();
    }

    private async Task StartMiniGameNowAsync(MiniGameType miniGameType)
    {
        var eventLabel = miniGameType == MiniGameType.BloodCastle ? "Blood Castle" : "Devil Square";
        try
        {
            var contexts = (this.Services.GetService<IList<IManageableServer>>() ?? [])
                .OfType<IGameServerContextProvider>()
                .Select(s => (IGameContext)s.Context)
                .ToList();
            if (contexts.Count == 0)
            {
                this._message = L($"No running game server found for {eventLabel}.", $"Không tìm thấy server game đang chạy cho {eventLabel}.");
                return;
            }

            var started = 0;
            foreach (var context in contexts)
            {
                var starter = context.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(miniGameType);
                if (starter is null || !starter.IsEnabledOn(context))
                {
                    continue;
                }

                await GameMasterEventActions.StartAsync(context, miniGameType, true, CancellationToken.None).ConfigureAwait(true);
                started++;
            }

            this._message = started > 0
                ? L($"{eventLabel} started on {started} server(s).", $"Đã mở {eventLabel} trên {started} server.")
                : L($"{eventLabel} is disabled or not configured on the running server(s).", $"{eventLabel} đang tắt hoặc chưa được cấu hình trên server đang chạy.");
        }
        catch (Exception ex)
        {
            this._message = AdminHostError.ForHost(ex, this.Logger, $"TestTools.StartMiniGameNowAsync({eventLabel}) failed");
        }
    }

    private string BuildDownloadUri()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Login,Password,Kind,Character");
        foreach (var item in this._lastCredentials)
        {
            sb.AppendLine($"{item.LoginName},{item.Password},{item.Kind},{item.CharacterName}");
        }

        return "data:text/plain;charset=utf-8," + Uri.EscapeDataString(sb.ToString());
    }
}
