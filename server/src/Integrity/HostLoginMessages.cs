// <copyright file="HostLoginMessages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

/// <summary>The texts of the host sign-in renewal, English and Vietnamese.</summary>
public static class HostLoginMessages
{
    /// <summary>What a player reads when a new account or character has to wait.</summary>
    public const string PausedEn = "New accounts and characters are paused: the host must sign in again.";

    /// <summary>The Vietnamese text of <see cref="PausedEn"/>.</summary>
    public const string PausedVi = "Tạm dừng tạo tài khoản và nhân vật mới: chủ server cần đăng nhập lại.";

    /// <summary>What a player with a character reads while restricted.</summary>
    public const string PlayerEn = "The host must sign in again. You can keep playing; nothing is lost.";

    /// <summary>The Vietnamese text of <see cref="PlayerEn"/>.</summary>
    public const string PlayerVi = "Chủ server cần đăng nhập lại. Bạn vẫn chơi bình thường, không mất gì cả.";

    /// <summary>Gets the reminder for a game master.</summary>
    /// <param name="status">The renewal's state.</param>
    /// <returns>The English and the Vietnamese text.</returns>
    public static (string En, string Vi) ForGameMaster(HostLoginStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.State switch
        {
            HostLoginState.StartLocked => (
                "[GM] The host must sign in again in the admin panel. If the server stops, it opens only after that.",
                "[GM] Chủ server cần đăng nhập lại ở trang quản trị. Nếu server tắt, phải đăng nhập mới mở lại được."),
            HostLoginState.Restricted => (
                $"[GM] The host must sign in again in the admin panel. In {status.DaysUntilLocked} day(s) the next start waits for it.",
                $"[GM] Chủ server cần đăng nhập lại ở trang quản trị. Còn {status.DaysUntilLocked} ngày, sau đó lần mở server kế tiếp phải chờ."),
            _ => (
                $"[GM] Please ask the host to sign in again in the admin panel within {status.DaysUntilRestricted} day(s).",
                $"[GM] Hãy nhắc chủ server đăng nhập lại ở trang quản trị trong {status.DaysUntilRestricted} ngày tới."),
        };
    }

    /// <summary>Gets the admin panel's banner text.</summary>
    /// <param name="status">The renewal's state.</param>
    /// <returns>The English and the Vietnamese text.</returns>
    public static (string En, string Vi) ForAdminPanel(HostLoginStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.State switch
        {
            HostLoginState.StartLocked => (
                $"It has been {status.DaysUsed} days since you signed in to your HNMO account. A running game keeps running, but it does not start again until you sign in. If the game is closed now, it opens by itself after you sign in. All players and data are safe.",
                $"Đã {status.DaysUsed} ngày kể từ lần bạn đăng nhập tài khoản HNMO. Game đang chạy vẫn chạy tiếp, nhưng sẽ không mở lại được cho đến khi bạn đăng nhập. Nếu game đang đóng, nó tự mở sau khi bạn đăng nhập. Người chơi và dữ liệu vẫn an toàn."),
            HostLoginState.Restricted => (
                $"It has been {status.DaysUsed} days since you signed in to your HNMO account. New accounts and characters are paused and only one game realm can start; existing players keep playing. In {status.DaysUntilLocked} day(s) the next start waits for your sign-in.",
                $"Đã {status.DaysUsed} ngày kể từ lần bạn đăng nhập tài khoản HNMO. Tạm dừng tạo tài khoản và nhân vật mới, chỉ mở được một cụm game; người chơi hiện có vẫn chơi bình thường. Còn {status.DaysUntilLocked} ngày, sau đó lần mở server kế tiếp phải chờ bạn đăng nhập."),
            HostLoginState.Reminder => (
                $"Please sign in to your HNMO account to renew your free server. In {status.DaysUntilRestricted} day(s) new accounts and characters pause until you do.",
                $"Hãy đăng nhập tài khoản HNMO để gia hạn server miễn phí. Còn {status.DaysUntilRestricted} ngày, sau đó tạm dừng tạo tài khoản và nhân vật mới cho đến khi bạn đăng nhập."),
            _ => (
                $"Your free server renews each time you sign in to your HNMO account. You last signed in {status.DaysUsed} days ago; sign in now to start a new period.",
                $"Server miễn phí được gia hạn mỗi lần bạn đăng nhập tài khoản HNMO. Lần đăng nhập gần nhất là {status.DaysUsed} ngày trước; đăng nhập ngay để bắt đầu kỳ mới."),
        };
    }
}
