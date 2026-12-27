// <copyright file="WorldDataMoveState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// What the launcher remembers of moving the world data of Season 6.3 into its own database (<c>save/world-data-move.json</c>).
/// Which database is the right one says only the record in the shared database; this file counts the tries and tells the host.
/// </summary>
/// <param name="State">One of <see cref="Pending"/>, <see cref="Failed"/>, <see cref="Done"/> and <see cref="Returning"/>.</param>
/// <param name="Tries">The tries of <paramref name="Version"/> which didn't end well, the running one included.</param>
/// <param name="Version">The HNMO version which tried it.</param>
/// <param name="Reason">Why it didn't work; see <see cref="WorldDataMoveTexts"/>.</param>
/// <param name="Detail">The technical detail of <paramref name="Reason"/>.</param>
/// <param name="NeededMegabytes">The needed disk space, for <c>disk-full</c>.</param>
/// <param name="FreeMegabytes">The free disk space, for <c>disk-full</c>.</param>
/// <param name="AtUtc">The time of the last change.</param>
internal sealed record WorldDataMoveState(
    string State,
    int Tries,
    string? Version,
    string? Reason = null,
    string? Detail = null,
    long? NeededMegabytes = null,
    long? FreeMegabytes = null,
    DateTime AtUtc = default)
{
    /// <summary>The name of the file in the save folder.</summary>
    internal const string FileName = "world-data-move.json";

    /// <summary>The data is being moved, or HNMO ended while it was.</summary>
    internal const string Pending = "pending";

    /// <summary>The last try didn't work, and nothing was changed.</summary>
    internal const string Failed = "failed";

    /// <summary>The data was moved, or there was none.</summary>
    internal const string Done = "done";

    /// <summary>The host wants the data back in the shared database, for an older HNMO; the next start brings it back.</summary>
    internal const string Returning = "returning";

    private const int WriteAttempts = 10;

    private static readonly TimeSpan WriteRetryDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>So many tries are made without being asked, each at a start of HNMO.</summary>
    internal const int MaxTries = 3;

    /// <summary>Gets a value indicating whether HNMO waits for the host's "Try again".</summary>
    internal bool GaveUp => this.State == Failed && this.Tries >= MaxTries;

    /// <summary>Gets a value indicating whether the host brought the data back and didn't ask for another try since.</summary>
    internal bool IsMovedBack => this.State == Failed && this.Reason == WorldDataMoveTexts.MovedBack;

    /// <summary>Reads the file.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The state, or <c>null</c> without a readable file.</returns>
    internal static WorldDataMoveState? Read(string saveDirectory)
    {
        try
        {
            var path = Path.Combine(saveDirectory, FileName);
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), BridgeJsonContext.Default.WorldDataMoveState)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the file in one step. A program which holds it for a moment (a virus scanner on Windows) gets time to let go of it.
    /// </summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file couldn't be written.</exception>
    internal void Write(string saveDirectory)
    {
        var path = Path.Combine(saveDirectory, FileName);
        var temporary = path + ".tmp";
        var text = JsonSerializer.Serialize(this, BridgeJsonContext.Default.WorldDataMoveState);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.WriteAllText(temporary, text);
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < WriteAttempts)
            {
                Thread.Sleep(WriteRetryDelay);
            }
        }
    }

    /// <summary>
    /// Decides whether this start tries the move. A new HNMO version counts its tries from the beginning, because it may have
    /// fixed what was in the way. After the host brought the data back, no version tries it before the host's "Try again".
    /// </summary>
    /// <param name="state">What was remembered.</param>
    /// <param name="version">The running HNMO version.</param>
    /// <returns><c>true</c> to try it.</returns>
    internal static bool ShallTry(WorldDataMoveState? state, string? version)
        => TriesOf(state, version) < MaxTries;

    /// <summary>Gets the tries which <paramref name="version"/> already made.</summary>
    /// <param name="state">What was remembered.</param>
    /// <param name="version">The running HNMO version.</param>
    /// <returns>The number.</returns>
    internal static int TriesOf(WorldDataMoveState? state, string? version)
        => state is not null && state.State != Done && (state.Version == version || state.IsMovedBack) ? state.Tries : 0;
}

/// <summary>What the pages show of the move.</summary>
/// <param name="State">"moving", "failed" when the last try didn't work, or "done" in the first days after the move.</param>
/// <param name="Percent">How much is done.</param>
/// <param name="AllGamesClosed">Whether all games wait for it, not only Season 6.3.</param>
/// <param name="CanTryAgain">Whether HNMO waits for the host's "Try again".</param>
/// <param name="TextEn">The text for the host in English.</param>
/// <param name="TextVi">The text for the host in Vietnamese.</param>
internal sealed record WorldDataMoveView(string State, int Percent, bool AllGamesClosed, bool CanTryAgain, string TextEn, string TextVi);

/// <summary>The texts for the host, in both languages.</summary>
internal static class WorldDataMoveTexts
{
    /// <summary>The shared host didn't start.</summary>
    internal const string SharedHostFailed = "shared-host-failed";

    /// <summary>The host brought the data back, so it stays there until the host wants something else.</summary>
    internal const string MovedBack = "moved-back";

    /// <summary>The played data of this server was moved. (The "moved" of the server program also stands for data which was brought back.)</summary>
    internal const string Moved = "old-data-moved";

    /// <summary>The installer of the update didn't confirm it.</summary>
    internal const string NotConfirmed = "not-confirmed";

    /// <summary>The state couldn't be written into its file.</summary>
    internal const string StateNotWritten = "state-not-written";

    /// <summary>PostgreSQL isn't HNMO's own and doesn't allow what the shared coins need.</summary>
    internal const string NoPreparedTransactions = "no-prepared-transactions";

    /// <summary>HNMO may not write into a needed folder inside the server folder.</summary>
    internal const string FolderNoRights = "folder-no-rights";

    /// <summary>Gets what the host reads after the move.</summary>
    internal static (string En, string Vi) Done =>
        ("The Season 6.3 data now has its own database. Nothing was lost; the old copy is kept.",
            "Dữ liệu Season 6.3 đã có cơ sở dữ liệu riêng. Không mất gì; bản cũ vẫn được giữ.");

    /// <summary>Notice emitted when Season 6.3 is off so its data move is deferred until it is switched on.</summary>
    internal static (string En, string Vi) DeferredUntilSeasonSixStarts =>
        ("Season 6.3 is off; its data is moved into its own database when it's switched on.",
            "Season 6.3 đang tắt; dữ liệu của nó sẽ được chuyển sang cơ sở dữ liệu riêng khi bật lại.");

    /// <summary>Notice emitted when the launcher begins moving Season 6.3's data into its own database at startup.</summary>
    internal static (string En, string Vi) StartingMove =>
        ("The Season 6.3 data gets its own database now. All games stay closed until it's done; the old data is kept.",
            "Dữ liệu Season 6.3 bắt đầu được chuyển sang cơ sở dữ liệu riêng. Tất cả game tạm đóng cho đến khi xong; dữ liệu cũ vẫn được giữ.");

    /// <summary>Notice emitted when Season 6.3 data already lives in its own database so startup adopts the split mode.</summary>
    internal static (string En, string Vi) AlreadyMoved =>
        ("The Season 6.3 data has its own database already; HNMO starts in the mode for it.",
            "Dữ liệu Season 6.3 đã có cơ sở dữ liệu riêng rồi; HNMO khởi động theo chế độ tương ứng.");

    /// <summary>Returns whether the active launcher UI culture or Unix locale resolves to Vietnamese.</summary>
    internal static bool IsVietnamese()
        => string.Equals(HostAgreement.LanguageOf(HostAccountCli.SystemLanguage()), "vi", StringComparison.OrdinalIgnoreCase);

    /// <summary>Picks English or Vietnamese notice text according to <paramref name="vietnamese"/> or <see cref="IsVietnamese"/>.</summary>
    /// <param name="notice">The English and Vietnamese notice pair.</param>
    /// <param name="vietnamese">Optional explicit language override.</param>
    /// <returns>The localized message.</returns>
    internal static string Pick((string En, string Vi) notice, bool? vietnamese = null)
        => (vietnamese ?? IsVietnamese()) ? notice.Vi : notice.En;

    /// <summary>Explains why the data wasn't moved.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The text in English and in Vietnamese.</returns>
    internal static (string En, string Vi) Explain(WorldDataMoveState state)
        => state.Reason switch
        {
            "disk-full" when state.NeededMegabytes is null => (
                "The disk is full.",
                "Ổ đĩa đã đầy."),
            "disk-full" => (
                string.Create(CultureInfo.InvariantCulture, $"The disk needs {state.NeededMegabytes} MB free, but only {state.FreeMegabytes} MB are."),
                string.Create(CultureInfo.InvariantCulture, $"Ổ đĩa cần còn trống {state.NeededMegabytes} MB, nhưng chỉ còn {state.FreeMegabytes} MB.")),
            "no-rights" => (
                "HNMO's database user may not create a database.",
                "Tài khoản cơ sở dữ liệu của HNMO không có quyền tạo cơ sở dữ liệu."),
            FolderNoRights => string.IsNullOrWhiteSpace(state.Detail)
                ? ("HNMO may not write into this folder.",
                   "HNMO không có quyền ghi vào thư mục này.")
                : ($"HNMO may not write into this folder ({state.Detail}).",
                   $"HNMO không có quyền ghi vào thư mục này ({state.Detail})."),
            "open-coin-transfers" => (
                "A coin transfer isn't finished yet.",
                "Còn một giao dịch coin chưa hoàn tất."),
            "in-use" => (
                "Another program uses the database.",
                "Một chương trình khác đang dùng cơ sở dữ liệu."),
            NoPreparedTransactions => (
                "Your PostgreSQL has the setting max_prepared_transactions = 0. Set it to 64 in postgresql.conf and restart PostgreSQL.",
                "PostgreSQL của anh/chị đang để max_prepared_transactions = 0. Hãy đặt thành 64 trong postgresql.conf rồi khởi động lại PostgreSQL."),
            "changed-twice" => (
                $"The same data was changed in the shared admin panel and in Season 6.3 since the move ({state.Detail}), and only one of both could stay. You can keep playing with this version; nothing is lost. If you need the older version, restore the backup from before the update; what was played since then is missing in it.",
                $"Cùng một dữ liệu đã bị đổi cả ở trang quản trị chung lẫn trong Season 6.3 từ lúc chuyển ({state.Detail}), nên chỉ giữ được một bên. Anh/chị cứ chơi tiếp bản này, không mất gì cả. Nếu cần bản cũ, hãy khôi phục bản sao lưu trước khi cập nhật; những gì chơi sau đó sẽ không có trong bản sao lưu."),
            "account-without-partner" => (
                $"Season 6.3 has accounts which the shared account list doesn't have: {state.Detail}. Their characters would be lost. If a login name was changed, change it back on the Accounts page; if the account is gone, create one with exactly this login name. Then try it again.",
                $"Season 6.3 có tài khoản không có trong danh sách tài khoản chung: {state.Detail}. Nếu tiếp tục, nhân vật của các tài khoản này sẽ mất. Nếu đã đổi tên đăng nhập, hãy đổi lại tên cũ ở trang Tài khoản; nếu tài khoản đã mất, hãy tạo lại đúng tên này. Sau đó thử lại."),
            "account-with-two-partners" => (
                $"It isn't clear to which shared account the characters of these Season 6.3 accounts belong, because a login name was changed or used again: {state.Detail}. You can keep playing with this version; nothing is lost.",
                $"Không rõ nhân vật của các tài khoản Season 6.3 sau thuộc tài khoản chung nào, vì tên đăng nhập đã bị đổi hoặc được dùng lại: {state.Detail}. Anh/chị cứ chơi tiếp bản này, không mất gì cả."),
            "unknown-table" => (
                $"The database has a table which this HNMO version doesn't know: {state.Detail}. It would be missing after the move.",
                $"Cơ sở dữ liệu có bảng mà bản HNMO này không biết: {state.Detail}. Nếu chuyển thì bảng này sẽ bị thiếu."),
            SharedHostFailed => (
                "The shared admin panel didn't start.",
                "Trang quản trị chung không khởi động được."),
            StateNotWritten => (
                $"The file {WorldDataMoveState.FileName} in the save folder couldn't be written. Close the program which uses it and check the free disk space.",
                $"Không ghi được tệp {WorldDataMoveState.FileName} trong thư mục save. Hãy đóng chương trình đang dùng tệp này và kiểm tra dung lượng trống của ổ đĩa."),
            NotConfirmed => (
                "The update wasn't confirmed yet.",
                "Bản cập nhật chưa được xác nhận."),
            _ => (
                "Something unexpected happened; the log has the details.",
                "Có lỗi bất ngờ; chi tiết nằm trong nhật ký."),
        };

    /// <summary>Says what happened and what comes next.</summary>
    /// <param name="state">The state.</param>
    /// <param name="seasonSixIsDown">Whether Season 6.3 didn't open afterwards or stopped by itself.</param>
    /// <returns>The text in English and in Vietnamese.</returns>
    internal static (string En, string Vi) Notice(WorldDataMoveState state, bool seasonSixIsDown = false)
    {
        if (state.Reason == MovedBack)
        {
            return ("The Season 6.3 data is back in the shared database, with everything played since. You can stop HNMO and install the older version now. To stay with this version, press \"Try again\" on the Seasons page.",
                "Dữ liệu Season 6.3 đã về lại cơ sở dữ liệu chung, gồm cả những gì đã chơi từ đó đến nay. Anh/chị có thể tắt HNMO và cài bản cũ hơn. Nếu muốn ở lại bản này, hãy bấm \"Thử lại\" ở trang Seasons.");
        }

        var (en, vi) = Explain(state);
        var (nowEn, nowVi) = seasonSixIsDown
            ? ("Your data is safe, nothing in it was changed. But Season 6.3 isn't running now: restart HNMO, and if that doesn't help, restart the computer.",
                "Dữ liệu vẫn an toàn, không có gì bị thay đổi. Nhưng hiện Season 6.3 không chạy: hãy khởi động lại HNMO, nếu vẫn không được thì khởi động lại máy tính.")
            : ("Nothing was changed, and the games open as before.",
                "Không có gì bị thay đổi, các game vẫn mở như trước.");
        return state.GaveUp
            ? ($"The Season 6.3 data couldn't be moved into its own database. {en} {nowEn} When it's solved, press \"Try again\" on the Seasons page.",
                $"Chưa chuyển được dữ liệu Season 6.3 sang cơ sở dữ liệu riêng. {vi} {nowVi} Xử lý xong, hãy bấm \"Thử lại\" ở trang Seasons.")
            : ($"The Season 6.3 data couldn't be moved into its own database. {en} {nowEn} HNMO tries it again when you restart it.",
                $"Chưa chuyển được dữ liệu Season 6.3 sang cơ sở dữ liệu riêng. {vi} {nowVi} HNMO sẽ thử lại khi anh/chị khởi động lại.");
    }

    /// <summary>Says that the data couldn't be brought back.</summary>
    /// <param name="result">Why.</param>
    /// <returns>The text in English and in Vietnamese.</returns>
    internal static (string En, string Vi) NotReturned(WorldDataMoveReportResult result)
    {
        var (en, vi) = Explain(new WorldDataMoveState(WorldDataMoveState.Failed, 1, null, result.Reason, result.Detail, result.NeededMegabytes, result.FreeMegabytes));
        return ($"The Season 6.3 data couldn't be brought back into the shared database. {en} Nothing was changed and all games run as before. Don't install an older version yet.",
            $"Chưa đưa được dữ liệu Season 6.3 về lại cơ sở dữ liệu chung. {vi} Không có gì bị thay đổi, các game vẫn chạy như trước. Khoan hãy cài bản cũ hơn.");
    }

    /// <summary>Gets the text for the pages while the data is brought back.</summary>
    internal static (string En, string Vi) MovingBack { get; } = (
        "The Season 6.3 data is being brought back into the shared database. All games stay closed until it's done.",
        "Đang đưa dữ liệu Season 6.3 về lại cơ sở dữ liệu chung. Tất cả game tạm đóng cho đến khi xong.");

    /// <summary>Says that the data is being moved.</summary>
    /// <param name="allGamesClosed">Whether all games wait for it, not only Season 6.3.</param>
    /// <returns>The text in English and in Vietnamese.</returns>
    internal static (string En, string Vi) Moving(bool allGamesClosed)
        => allGamesClosed
            ? ("The Season 6.3 data is being moved into its own database. All games stay closed until it's done. The old data is kept.",
                "Đang chuyển dữ liệu Season 6.3 sang cơ sở dữ liệu riêng. Tất cả game tạm đóng cho đến khi xong. Dữ liệu cũ vẫn được giữ lại.")
            : ("The Season 6.3 data is being moved into its own database. Season 6.3 opens when it's done. The old data is kept.",
                "Đang chuyển dữ liệu Season 6.3 sang cơ sở dữ liệu riêng. Xong thì Season 6.3 sẽ mở. Dữ liệu cũ vẫn được giữ lại.");

    /// <summary>Names a step for the progress bar.</summary>
    /// <param name="step">The step, as the server program names it.</param>
    /// <param name="done">The finished tables.</param>
    /// <param name="total">All tables.</param>
    /// <returns>The text.</returns>
    internal static string Step(string? step, int done, int total)
        => step switch
        {
            "copying" => string.Create(CultureInfo.InvariantCulture, $"Moving the Season 6.3 data: copying ({done} of {total} tables)"),
            "comparing" => string.Create(CultureInfo.InvariantCulture, $"Moving the Season 6.3 data: comparing ({done} of {total} tables)"),
            "finishing" => "Moving the Season 6.3 data: finishing",
            _ => "Moving the Season 6.3 data: preparing",
        };
}

/// <summary>A line which the server program writes while it moves the data.</summary>
/// <param name="Step">The step.</param>
/// <param name="Done">The finished tables of the step.</param>
/// <param name="Total">All tables of the step.</param>
/// <param name="Result">The result, only on the last line.</param>
internal sealed record WorldDataMoveReport(string? Step, int Done, int Total, WorldDataMoveReportResult? Result)
{
    /// <summary>The start of such a line.</summary>
    internal const string LinePrefix = "HNMO-MOVE ";

    /// <summary>Gets how much of the move is done; copying takes the most time.</summary>
    internal double Fraction
    {
        get
        {
            var part = this.Total > 0 ? Math.Clamp((double)this.Done / this.Total, 0, 1) : 0;
            return this.Step switch
            {
                "copying" => 0.05 + (0.65 * part),
                "comparing" => 0.7 + (0.25 * part),
                "finishing" => 0.95,
                _ => 0,
            };
        }
    }

    /// <summary>Reads a line of the server program.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The report, or <c>null</c> for any other line.</returns>
    internal static WorldDataMoveReport? Parse(string line)
    {
        if (!line.StartsWith(LinePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(line.AsSpan(LinePrefix.Length), BridgeJsonContext.Default.WorldDataMoveReport);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The result of the server program.</summary>
/// <param name="Ok">Whether the data is where it should be.</param>
/// <param name="Reason">What happened.</param>
/// <param name="Detail">The technical detail.</param>
/// <param name="NeededMegabytes">The needed disk space.</param>
/// <param name="FreeMegabytes">The free disk space.</param>
internal sealed record WorldDataMoveReportResult(bool Ok, string? Reason, string? Detail = null, long? NeededMegabytes = null, long? FreeMegabytes = null);
