// <copyright file="NewerDataText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// What the host reads when this version doesn't start, because a newer version already moved the game data
/// (<see cref="HostSettingsStore.NewerDataExitCode"/>). The game server and the launcher show the same text.
/// </summary>
public static class NewerDataText
{
    /// <summary>
    /// The English text.
    /// </summary>
    public const string En = "A newer HNMO version has already moved this server's game data, so this version can't use it. Nothing was changed. "
        + "Install the newer HNMO version again, or restore the backup from before that update.";

    /// <summary>
    /// The Vietnamese text.
    /// </summary>
    public const string Vi = "Một phiên bản HNMO mới hơn đã chuyển dữ liệu game của máy chủ này, nên phiên bản này không dùng được dữ liệu đó. Chưa có gì bị thay đổi. "
        + "Hãy cài lại phiên bản HNMO mới hơn, hoặc khôi phục bản sao lưu từ trước lần cập nhật đó.";

    /// <summary>
    /// Both texts.
    /// </summary>
    public const string Both = En + " / " + Vi;
}
