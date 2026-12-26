// <copyright file="HostSettingsUnreadableException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.IO;

/// <summary>
/// The host's settings file is there, but it can't be read: it is damaged, or another program holds it, or HNMO isn't
/// allowed to read it. It is never written over then, because every setting of the host would be lost.
/// </summary>
public sealed class HostSettingsUnreadableException : IOException, IHostVisibleException
{
    /// <summary>What happened and what to do, in English.</summary>
    public const string En = "HNMO can't read the host's settings file " + HostSettingsStore.FileName + " in the save folder. The file was not changed. "
        + "If another program has it open, close that program and start HNMO again. If the file is damaged, correct it in a text editor. "
        + "If you can't, restore your latest backup on the Server control page. If HNMO doesn't start, rename the damaged file first: HNMO then starts with default settings. "
        + "If you had changed the database password, also make a new " + HostSettingsStore.FileName + " which holds only { \"DatabasePassword\": \"your password\" }.";

    /// <summary>What happened and what to do, in Vietnamese.</summary>
    public const string Vi = "HNMO không đọc được tệp cài đặt máy chủ " + HostSettingsStore.FileName + " trong thư mục save. Tệp không bị thay đổi. "
        + "Nếu chương trình khác đang mở tệp này, hãy đóng chương trình đó rồi khởi động lại HNMO. Nếu tệp bị hỏng, hãy sửa lại bằng trình soạn thảo văn bản. "
        + "Nếu không sửa được, hãy khôi phục bản sao lưu mới nhất ở trang Điều khiển máy chủ. Nếu HNMO không khởi động, trước đó hãy đổi tên tệp bị hỏng: HNMO sẽ chạy với cài đặt mặc định. "
        + "Nếu bạn đã đổi mật khẩu cơ sở dữ liệu, hãy tạo thêm tệp " + HostSettingsStore.FileName + " mới chỉ chứa { \"DatabasePassword\": \"mật khẩu của bạn\" }.";

    /// <summary>Both texts.</summary>
    public const string Both = En + " / " + Vi;

    /// <summary>What the host reads in English when seasons which were refused couldn't be switched back in the file.</summary>
    public const string SeasonsNotTakenBackEn = "The settings file " + HostSettingsStore.FileName + " still holds the new choice, because HNMO couldn't read or change the file just now. "
        + "Load the Seasons page again, check the seasons and save.";

    /// <summary>The same in Vietnamese.</summary>
    public const string SeasonsNotTakenBackVi = "Tệp cài đặt " + HostSettingsStore.FileName + " vẫn giữ lựa chọn mới vì HNMO vừa rồi không đọc hoặc thay đổi được tệp. "
        + "Hãy tải lại trang Season, kiểm tra các Season rồi lưu.";

    private const string OldCopy = "Nothing was saved: when this page was opened, HNMO couldn't read the host's settings file " + HostSettingsStore.FileName + ". Load the page again and repeat the change. / "
        + "Chưa lưu gì: khi mở trang này, HNMO không đọc được tệp cài đặt máy chủ " + HostSettingsStore.FileName + ". Hãy tải lại trang rồi thực hiện lại thay đổi.";

    /// <summary>
    /// Initializes a new instance of the <see cref="HostSettingsUnreadableException"/> class.
    /// </summary>
    /// <param name="cause">Why the file can't be read; <see langword="null"/> when it holds no settings.</param>
    public HostSettingsUnreadableException(Exception? cause)
        : base(Both, cause)
    {
    }

    private HostSettingsUnreadableException(string message)
        : base(message)
    {
    }

    /// <summary>The file can be read again, but the settings to save are from a time when it couldn't.</summary>
    /// <returns>The exception, with a text which says what to do.</returns>
    public static HostSettingsUnreadableException ForOldCopy() => new(OldCopy);
}
