// <copyright file="HostSettingsUnreadableException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.IO;

/// <summary>
/// The host's settings file is there, but it can't be read: it is damaged, or another program holds it, or HNMO isn't
/// allowed to read it. It is never written over then, because every setting of the host would be lost.
/// </summary>
public sealed class HostSettingsUnreadableException : IOException
{
    /// <summary>What happened and what to do, in English.</summary>
    public const string En = "HNMO can't read the host's settings file " + HostSettingsStore.FileName + " in the save folder. The file was not changed. "
        + "If another program has it open, close that program. If the file is damaged, put back " + HostSettingsStore.FileName + " from the latest backup in save/backups "
        + "(a backup leaves out the database password: if you changed it, enter it again as DatabasePassword). Then start HNMO again.";

    /// <summary>What happened and what to do, in Vietnamese.</summary>
    public const string Vi = "HNMO không đọc được tệp cài đặt máy chủ " + HostSettingsStore.FileName + " trong thư mục save. Tệp không bị thay đổi. "
        + "Nếu chương trình khác đang mở tệp này, hãy đóng chương trình đó. Nếu tệp bị hỏng, hãy lấy lại " + HostSettingsStore.FileName + " từ bản sao lưu mới nhất trong save/backups "
        + "(bản sao lưu không chứa mật khẩu cơ sở dữ liệu: nếu đã đổi, hãy nhập lại ở mục DatabasePassword). Sau đó khởi động lại HNMO.";

    /// <summary>Both texts.</summary>
    public const string Both = En + " / " + Vi;

    /// <summary>
    /// Initializes a new instance of the <see cref="HostSettingsUnreadableException"/> class.
    /// </summary>
    /// <param name="cause">Why the file can't be read; <see langword="null"/> when it holds no settings.</param>
    public HostSettingsUnreadableException(Exception? cause)
        : base(Both, cause)
    {
    }
}
