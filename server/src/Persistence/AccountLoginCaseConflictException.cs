// <copyright file="AccountLoginCaseConflictException.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// Raised when a login or canonical account operation cannot resolve a unique account because pre-existing
/// database rows differ only by letter case, requiring a manual host rename before sign-in or coin changes.
/// </summary>
public sealed class AccountLoginCaseConflictException : InvalidOperationException
{
    /// <summary>Localized English error explaining why login and coin actions are refused.</summary>
    public const string DefaultMessageEn =
        "This login name conflicts with another account that differs only by letter case. Ask the server host to rename duplicate accounts manually in the Admin Panel before signing in or modifying coins.";

    /// <summary>Localized Vietnamese error explaining why login and coin actions are refused.</summary>
    public const string DefaultMessageVi =
        "Tên đăng nhập này đang trùng với một tài khoản khác chỉ khác chữ hoa/thường. Vui lòng liên hệ chủ máy chủ đổi tên thủ công một tài khoản trong Trang Quản Trị trước khi đăng nhập hoặc giao dịch coin.";

    /// <summary>Initializes a new instance of the <see cref="AccountLoginCaseConflictException"/> class.</summary>
    /// <param name="loginName">The normalized or requested login name (never exposed into untrusted server logs).</param>
    /// <param name="matchCount">The number of matching non-template, non-bot accounts found.</param>
    public AccountLoginCaseConflictException(string loginName, int matchCount = 2)
        : base($"{DefaultMessageEn} ({DefaultMessageVi})")
    {
        this.LoginName = loginName;
        this.MatchCount = matchCount;
    }

    /// <summary>Gets the requested login name associated with the conflict.</summary>
    public string LoginName { get; }

    /// <summary>Gets the number of conflicting non-template, non-bot rows matched.</summary>
    public int MatchCount { get; }

    /// <summary>Gets the English refusal message.</summary>
    public string MessageEn => DefaultMessageEn;

    /// <summary>Gets the Vietnamese refusal message.</summary>
    public string MessageVi => DefaultMessageVi;
}
