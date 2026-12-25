// <copyright file="AccountLoginCaseConflictException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Several accounts have login names which differ only in upper and lower case, so that nobody knows which one is meant.</summary>
/// <param name="loginName">The login name.</param>
/// <param name="matchCount">The number of accounts.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public class AccountLoginCaseConflictException(string loginName, int matchCount) : InvalidOperationException($"{DefaultMessageEn} {DefaultMessageVi}")
{
    /// <summary>The message in English.</summary>
    public const string DefaultMessageEn = "Several accounts have this login name in upper and lower case. Please ask the administrator.";

    /// <summary>The message in Vietnamese.</summary>
    public const string DefaultMessageVi = "Có nhiều tài khoản trùng tên đăng nhập, chỉ khác chữ hoa và chữ thường. Hãy liên hệ quản trị viên.";

    /// <summary>Gets the login name.</summary>
    public string LoginName { get; } = loginName;

    /// <summary>Gets the number of accounts.</summary>
    public int MatchCount { get; } = matchCount;
}
