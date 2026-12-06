// <copyright file="ServerControlText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

internal static class ServerControlText
{
    public static string Title => Translate("Server control", "Điều khiển máy chủ", "Serversteuerung", "服务器控制");

    public static string Help => Translate(
        "Stop HNMO from the card below. Opened from the launcher on the host computer, this page also shows the service console: start, stop and restart the local services, read their logs, and manage updates, ports and database backups. Opened anywhere else, only Stop HNMO is shown. Read the confirmation before stopping a service or applying an update.",
        "Tắt HNMO bằng thẻ bên dưới. Khi mở từ trình khởi chạy trên máy host, trang này còn hiện bảng điều khiển dịch vụ: bật, tắt, khởi động lại các dịch vụ trên máy, xem nhật ký, quản lý cập nhật, cổng và sao lưu cơ sở dữ liệu. Mở từ nơi khác thì chỉ có Tắt HNMO. Đọc xác nhận trước khi dừng dịch vụ hoặc cập nhật.",
        "Beenden Sie HNMO über die Karte unten. Über das Startprogramm auf dem Hostcomputer geöffnet, zeigt diese Seite auch die Dienstkonsole: lokale Dienste starten, stoppen und neu starten, Protokolle lesen sowie Updates, Ports und Datenbanksicherungen verwalten. Anderswo geöffnet, wird nur HNMO beenden angezeigt.",
        "通过下方卡片关闭 HNMO。从主机上的启动器打开时，此页还会显示服务控制台：启动、停止和重启本地服务，查看日志，并管理更新、端口和数据库备份。从其他位置打开时，只显示关闭 HNMO。");

    private static string Translate(string en, string vi, string de, string zh) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "vi" => vi,
            "de" => de,
            "zh" => zh,
            _ => en,
        };
}
