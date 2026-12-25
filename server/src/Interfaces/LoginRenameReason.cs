// <copyright file="LoginRenameReason.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Why a login name wasn't changed.</summary>
public static class LoginRenameReason
{
    /// <summary>The backup before the change didn't work.</summary>
    public const string NoBackup = "no-backup";

    /// <summary>No account has the old name.</summary>
    public const string NotFound = "not-found";

    /// <summary>The account is one of a bot, a template, or deleted.</summary>
    public const string NotAPlayer = "not-a-player";

    /// <summary>Two accounts have the old name, one with other large and small letters.</summary>
    public const string TwoSpellings = "two-spellings";

    /// <summary>An account in one of the seasons has the new name.</summary>
    public const string NameTaken = "name-taken";

    /// <summary>The new name is too long, empty, or has characters which a login name can't have.</summary>
    public const string NameInvalid = "name-invalid";

    /// <summary>The new name has a word which is banned or reserved on this server.</summary>
    public const string NameReserved = "name-reserved";

    /// <summary>A deleted account had the new name, or something of it is still there.</summary>
    public const string NameUsedBefore = "name-used-before";

    /// <summary>Coins or items of the account are still on their way.</summary>
    public const string PaymentOpen = "payment-open";

    /// <summary>Something can't be read, so nobody knows whether the name is free.</summary>
    public const string CannotRead = "cannot-read";

    /// <summary>It failed on the way, and the account has its old name again.</summary>
    public const string Failed = "failed";

    /// <summary>A backup was restored while the change was interrupted; the accounts have the names of the backup.</summary>
    public const string Restored = "restored";

    /// <summary>Gets all reasons.</summary>
    public static IReadOnlyList<string> All { get; } =
        [NoBackup, NotFound, NotAPlayer, TwoSpellings, NameTaken, NameInvalid, NameReserved, NameUsedBefore, PaymentOpen, CannotRead, Failed, Restored];

    /// <summary>Explains a reason to the host, and what the host can do.</summary>
    /// <param name="reason">The reason.</param>
    /// <returns>The text in English and in Vietnamese.</returns>
    public static (string En, string Vi) Explain(string? reason) => reason switch
    {
        NoBackup => (
            "The backup before the change didn't work, so nothing was changed. Check that the disk has free space, then ask for the change again.",
            "Không tạo được bản sao lưu trước khi đổi nên chưa đổi gì cả. Hãy kiểm tra ổ đĩa còn chỗ trống rồi yêu cầu đổi lại."),
        NotFound => (
            "No account has this login name any more.",
            "Không còn tài khoản nào có tên đăng nhập này."),
        NotAPlayer => (
            "Only the login name of a player can be changed, not the one of a bot, a template or a deleted account.",
            "Chỉ đổi được tên đăng nhập của người chơi, không đổi được tên của bot, tài khoản mẫu hay tài khoản đã xóa."),
        TwoSpellings => (
            "Two accounts have this login name, only with other large and small letters. HNMO can't tell which one owns what.",
            "Có hai tài khoản cùng tên đăng nhập này, chỉ khác chữ hoa và chữ thường. HNMO không biết đồ nào của tài khoản nào."),
        NameTaken => (
            "Another account has the new login name in one of the seasons, or gets it at the next start.",
            "Tên đăng nhập mới đã có tài khoản khác dùng ở một season, hoặc sắp được đổi cho tài khoản khác ở lần khởi động tới."),
        NameInvalid => (
            "The new login name needs 3 to 10 letters (A-Z) or digits, and must differ from the present one by more than large and small letters.",
            "Tên đăng nhập mới cần từ 3 đến 10 chữ cái không dấu (A-Z) hoặc chữ số, và phải khác tên hiện tại (không chỉ khác chữ hoa, chữ thường)."),
        NameReserved => (
            "The new login name contains a word which is banned or reserved on this server.",
            "Tên đăng nhập mới có từ bị cấm hoặc được giữ riêng trên máy chủ này."),
        NameUsedBefore => (
            "The new login name belonged to another account before. Choose one which was never used.",
            "Tên đăng nhập mới từng thuộc về tài khoản khác. Hãy chọn tên chưa ai dùng bao giờ."),
        PaymentOpen => (
            "Coins, items or a payment of this account are still on their way. Let HNMO finish them, then ask for the change again.",
            "Tài khoản này còn coin, vật phẩm hoặc khoản thanh toán đang xử lý. Hãy để HNMO xử lý xong rồi yêu cầu đổi lại."),
        CannotRead => (
            "HNMO couldn't read all data, so it isn't sure that the new login name is free. The log says what is wrong.",
            "HNMO không đọc được hết dữ liệu nên không chắc tên đăng nhập mới còn trống. Nhật ký ghi rõ lỗi ở đâu."),
        Restored => (
            "A backup was restored during the change. The accounts have the login names of the backup.",
            "Đã khôi phục một bản sao lưu trong lúc đang đổi. Các tài khoản có tên đăng nhập như trong bản sao lưu."),
        _ => (
            "Something went wrong during the change, and the account has its old login name again. The log says what happened.",
            "Có lỗi trong lúc đổi và tài khoản đã trở lại tên đăng nhập cũ. Nhật ký ghi rõ lỗi gì."),
    };
}
