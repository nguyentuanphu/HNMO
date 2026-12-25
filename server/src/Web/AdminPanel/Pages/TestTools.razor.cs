// <copyright file="TestTools.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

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

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        var persistence = this.Services.GetService<IPersistenceContextProvider>();
        if (persistence is not null)
        {
            this._service = new TestToolsService(persistence, this.Services.GetService<GameConfiguration>(), sharedPersistence: this.Services.GetService<ISharedPersistenceContextProvider>());
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task CreateTestAccountsAsync()
    {
        if (this._service is null)
        {
            return;
        }

        var list = await this._service.CreateTestAccountsAsync(this._accPrefix, this._accCount, this._accPreset).ConfigureAwait(true);
        this._lastCredentials.Clear();
        this._lastCredentials.AddRange(list);
        this._message = L($"Created {list.Count} test account(s).", $"Đã tạo {list.Count} tài khoản thử.");
    }

    private async Task CreateGmAccountsAsync()
    {
        if (this._service is null)
        {
            return;
        }

        var list = await this._service.CreateGmAccountsAsync(this._gmPrefix, this._gmCount, this._gmRights).ConfigureAwait(true);
        this._lastCredentials.Clear();
        this._lastCredentials.AddRange(list);
        this._message = L($"Created {list.Count} GM account(s).", $"Đã tạo {list.Count} tài khoản GM.");
    }

    private void StartBots()
    {
        if (this._service is null)
        {
            return;
        }

        if (HNMO.GameLogic.Bots.BotLimit.IsLimited)
        {
            this._message = L("Link an HNMO account first (page Host profile).", "Hãy liên kết tài khoản HNMO trước (trang Hồ sơ máy chủ).");
            return;
        }

        var count = this._service.StartBots(this._botCount, [this._botMap], this._botBehaviour);
        this._message = L($"Started {count} bot(s).", $"Đã bật {count} bot.");
    }

    private void StopBots()
    {
        if (this._service is null)
        {
            return;
        }

        var stopped = this._service.StopAllBots();
        this._message = L($"Stopped {stopped} bot(s).", $"Đã dừng {stopped} bot.");
    }

    private async Task DeleteAllAsync()
    {
        this._confirmDelete = false;
        if (this._service is null)
        {
            return;
        }

        var deleted = await this._service.DeleteAllTestDataAsync().ConfigureAwait(true);
        this._lastCredentials.Clear();
        this._message = L($"Deleted {deleted} test account(s) and stopped all bots.", $"Đã xoá {deleted} tài khoản thử và dừng toàn bộ bot.");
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
