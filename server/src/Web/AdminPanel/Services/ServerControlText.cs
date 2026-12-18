// <copyright file="ServerControlText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

internal static class ServerControlText
{
    public static string Title => L("Server control", "Điều khiển máy chủ");

    public static string Help => L(
        "Manage Season 6.3, Season 9, Arena, Classic 0.97d, database, web game, logs, backups (restore asks first), startup/service and Stop HNMO right here.",
        "Quản lý Season 6.3, Season 9, Arena, Classic 0.97d, cơ sở dữ liệu, web game, nhật ký, sao lưu (khôi phục sẽ hỏi xác nhận), khởi động cùng máy và Tắt HNMO ngay tại đây.");

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
