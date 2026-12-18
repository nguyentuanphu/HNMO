// <copyright file="ServerControlText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

internal static class ServerControlText
{
    public static string Title => Translate("Server control", "Điều khiển máy chủ", "Serversteuerung", "服务器控制");

    public static string Help => Translate(
        "Manage Season 6.3, Season 9, Arena, Classic 0.97d, database, web game, logs, backups (restore asks first), startup/service and Stop HNMO right here.",
        "Quản lý Season 6.3, Season 9, Arena, Classic 0.97d, cơ sở dữ liệu, web game, nhật ký, sao lưu (khôi phục sẽ hỏi xác nhận), khởi động cùng máy và Tắt HNMO ngay tại đây.",
        "Verwalten Sie Season 6.3, Season 9, Arena, Classic 0.97d, Datenbank, Web-Spiel, Protokolle, Backups, Autostart und HNMO beenden direkt hier.",
        "在此直接管理 Season 6.3、Season 9、Arena、Classic 0.97d、数据库、网页游戏、日志、备份（恢复前会确认）、开机启动和关闭 HNMO。");

    private static string Translate(string en, string vi, string de, string zh) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "vi" => vi,
            "de" => de,
            "zh" => zh,
            _ => en,
        };
}
