// <copyright file="BotAccountTestPanel.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Threading;
using HNMO.Web.AdminPanel.Services.BotAccounts;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static HNMO.Web.AdminPanel.Components.BotTestTexts;

/// <summary>
/// Starts and shows the test with real accounts.
/// </summary>
public partial class BotAccountTestPanel : IDisposable
{
    private readonly CancellationTokenSource _disposed = new();
    private BotAccountTestService? _service;
    private string? _message;
    private bool _isStarting;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private ILogger<BotAccountTestPanel> Logger { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        this._disposed.Cancel();
        this._disposed.Dispose();
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this._service = this.Services.GetService<BotAccountTestService>();
        if (this._service is not null)
        {
            _ = this.RefreshAsync(this._disposed.Token);
        }
    }

    private static string GetStep(BotAccountStep step) => step switch
    {
        BotAccountStep.MakeAccounts => L("Make four accounts", "Tạo bốn tài khoản"),
        BotAccountStep.SignIn => L("Sign in", "Đăng nhập"),
        BotAccountStep.Vault => L("Put an item and zen into the vault", "Cất đồ và zen vào kho"),
        BotAccountStep.Trade => L("Trade items and zen", "Giao dịch đồ và zen"),
        BotAccountStep.Mix => L("Mix at the Chaos Goblin", "Ép đồ ở Yêu Tinh Hỗn Nguyên"),
        BotAccountStep.Party => L("Make a party and leave it", "Lập tổ đội rồi rời ra"),
        BotAccountStep.Jewel => L("Use a jewel on an item", "Ép ngọc vào món đồ"),
        BotAccountStep.Store => L("Two buyers at one personal store", "Hai người cùng mua ở một gian hàng"),
        BotAccountStep.CashShop => L("Buy in the cash shop with coins", "Mua ở cửa hàng bằng coin"),
        BotAccountStep.Guild => L("Found a guild and join it", "Lập hội và xin vào hội"),
        BotAccountStep.Quest => L("Do the first quests of a class", "Làm nhiệm vụ đầu của nhân vật"),
        BotAccountStep.LogOut => L("Log out, compare with the saved data", "Thoát ra, so với dữ liệu đã lưu"),
        BotAccountStep.ComeBack => L("Come back, empty the vault", "Vào lại, lấy đồ trong kho ra"),
        BotAccountStep.LeaveGuild => L("Leave the guild and end it", "Rời hội và giải tán hội"),
        BotAccountStep.LostConnection => L("Lose the connection in a trade, compare again", "Mất mạng giữa lúc giao dịch, so lại"),
        BotAccountStep.RemoveAccounts => L("Delete the accounts", "Xoá tài khoản thử"),
        _ => step.ToString(),
    };

    private async Task StartAsync()
    {
        this._message = null;
        this._isStarting = true;
        try
        {
            if (!await this._service!.TryStartAsync().ConfigureAwait(true))
            {
                this._message = L("Another test run goes on, here or in another season. Try again when it is over.", "Đang có lượt thử khác, ở đây hoặc ở season khác. Đợi xong rồi thử lại.");
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The test with real accounts couldn't start.");
            this._message = L("The test couldn't start. The server's log says why.", "Không bắt đầu được. Xem lý do trong nhật ký server.");
        }
        finally
        {
            this._isStarting = false;
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            (BotAccountTest?, bool) shown = default;
            while (true)
            {
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                var test = this._service!.Current;
                var latest = (test, test?.IsRunning is true);

                // A test may begin and end between two looks.
                if (latest.Item2 || latest != shown)
                {
                    await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
                }

                shown = latest;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // The page was closed.
        }
    }
}
