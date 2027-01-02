// Real pre-update readiness check (Row 44): reads real free disk space, PostgreSQL PG_VERSION / reachability,
// and running player count across active realms, and blocks an update only for a real reason.
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>Result of the pre-update readiness check.</summary>
internal sealed record UpdateReadinessCheck(
    long? FreeBytes,
    long RequiredBytes,
    string? DatabaseVersion,
    bool DatabaseConfigured,
    bool DatabaseUp,
    int? RunningPlayers,
    bool Blocked,
    string? MessageKey,
    string? MessageEn,
    string? MessageVi);

/// <summary>Evaluates real host readiness before starting an HNMO update.</summary>
internal static class UpdateReadiness
{
    public const long MinimumRequiredBytes = 512L * 1024 * 1024;

    public static long ComputeRequiredBytes(long downloadBytes)
        => Math.Max(MinimumRequiredBytes, Math.Max(0L, downloadBytes) * 3L);

    public static string? ReadDatabaseVersion(string saveDir, string? databaseDirectory = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(databaseDirectory))
        {
            candidates.Add(Path.Combine(databaseDirectory, "PG_VERSION"));
        }

        if (!string.IsNullOrWhiteSpace(saveDir))
        {
            candidates.Add(Path.Combine(saveDir, "database", "PG_VERSION"));
        }

        foreach (var path in candidates)
        {
            try
            {
                if (File.Exists(path))
                {
                    var text = File.ReadAllText(path).Trim();
                    if (text.Length > 0)
                    {
                        return text;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep probing other candidates.
            }
        }

        return null;
    }

    public static async Task<bool> ProbeDatabaseTcpAsync(int port, CancellationToken cancellationToken)
    {
        if (port is <= 0 or > 65535)
        {
            return false;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            using var tcp = new System.Net.Sockets.TcpClient();
            await tcp.ConnectAsync(System.Net.IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
            return tcp.Connected;
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    public static async Task<int?> ProbeRunningPlayersAsync(
        HttpClient http,
        IReadOnlyList<string> adminUrls,
        string hostToken,
        CancellationToken cancellationToken)
    {
        if (adminUrls.Count == 0)
        {
            return null;
        }

        var urls = adminUrls.Where(u => !string.IsNullOrWhiteSpace(u)).ToArray();
        if (urls.Length == 0)
        {
            return null;
        }

        // Probe every realm in parallel so worst-case latency is ~3s instead of N * 3s.
        var counts = await Task.WhenAll(urls.Select(async adminUrl =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                using var request = new HttpRequestMessage(HttpMethod.Post, adminUrl.TrimEnd('/') + LauncherHostUpdateActions.NoticePath)
                {
                    Content = JsonContent.Create(new { }),
                };
                if (!string.IsNullOrWhiteSpace(hostToken))
                {
                    request.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, hostToken);
                }

                using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return (int?)null;
                }

                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
                if (doc.RootElement.TryGetProperty("players", out var playersEl)
                    && playersEl.ValueKind == JsonValueKind.Number
                    && playersEl.TryGetInt32(out var count))
                {
                    return (int?)Math.Max(0, count);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
            {
                // Realm may be stopped or unreachable; do not fail readiness for that.
            }

            return (int?)null;
        })).ConfigureAwait(false);

        int? total = null;
        foreach (var count in counts)
        {
            if (count.HasValue)
            {
                total = (total ?? 0) + count.Value;
            }
        }

        return total;
    }

    public static async Task<UpdateReadinessCheck> EvaluateAsync(
        string saveDir,
        long downloadBytes,
        Func<(bool Ok, long FreeBytes)> freeSpaceProbe,
        string? databaseDirectory,
        Func<CancellationToken, Task<bool>> databaseUpProbe,
        Func<CancellationToken, Task<int?>> runningPlayersProbe,
        bool restoreInProgress,
        bool backupInProgress,
        bool isHostLocked,
        CancellationToken cancellationToken)
    {
        var requiredBytes = ComputeRequiredBytes(downloadBytes);
        var (diskOk, rawFree) = freeSpaceProbe();
        long? freeBytes = diskOk ? rawFree : null;

        var dbVersion = ReadDatabaseVersion(saveDir, databaseDirectory);
        var dbConfigured = !string.IsNullOrWhiteSpace(dbVersion);
        var dbUp = dbConfigured && await databaseUpProbe(cancellationToken).ConfigureAwait(false);
        var runningPlayers = await runningPlayersProbe(cancellationToken).ConfigureAwait(false);

        if (restoreInProgress)
        {
            return new UpdateReadinessCheck(
                freeBytes,
                requiredBytes,
                dbVersion,
                dbConfigured,
                dbUp,
                runningPlayers,
                Blocked: true,
                MessageKey: "restoreInProgress",
                MessageEn: "Cannot start an update while a backup restore is in progress. Try again once the restore completes.",
                MessageVi: "Không thể cập nhật trong khi đang khôi phục bản sao lưu.");
        }

        if (backupInProgress)
        {
            return new UpdateReadinessCheck(
                freeBytes,
                requiredBytes,
                dbVersion,
                dbConfigured,
                dbUp,
                runningPlayers,
                Blocked: true,
                MessageKey: "backupInProgress",
                MessageEn: "Cannot start an update while a backup is in progress. Try again once the backup completes.",
                MessageVi: "Không thể cập nhật trong khi đang sao lưu.");
        }

        if (isHostLocked)
        {
            return new UpdateReadinessCheck(
                freeBytes,
                requiredBytes,
                dbVersion,
                dbConfigured,
                dbUp,
                runningPlayers,
                Blocked: true,
                MessageKey: GameLauncher.HostLockedMessageKey,
                MessageEn: "HNMO is locked (emergency lock). Unlock it with Start, then update.",
                MessageVi: "HNMO đang bị khóa khẩn cấp. Hãy mở khóa bằng nút Bật rồi cập nhật.");
        }

        if (freeBytes is { } available && available < requiredBytes)
        {
            var freeGb = Math.Max(0.0, available / (1024.0 * 1024.0 * 1024.0));
            var needGb = Math.Max(0.1, requiredBytes / (1024.0 * 1024.0 * 1024.0));
            return new UpdateReadinessCheck(
                freeBytes,
                requiredBytes,
                dbVersion,
                dbConfigured,
                dbUp,
                runningPlayers,
                Blocked: true,
                MessageKey: "insufficientDiskSpace",
                MessageEn: $"Not enough free disk space on this drive ({freeGb:0.0} GB free; about {needGb:0.0} GB needed). Free up some space and try again.",
                MessageVi: $"Ổ đĩa không còn đủ dung lượng trống (còn {freeGb:0.0} GB; cần khoảng {needGb:0.0} GB). Hãy dọn bớt dung lượng rồi thử lại.");
        }

        if (dbConfigured && !dbUp)
        {
            return new UpdateReadinessCheck(
                freeBytes,
                requiredBytes,
                dbVersion,
                dbConfigured,
                dbUp,
                runningPlayers,
                Blocked: true,
                MessageKey: "backupMissingDb",
                MessageEn: $"The database (PostgreSQL {dbVersion}) is not reachable, so the pre-update backup cannot run. Start HNMO fully, then try again.",
                MessageVi: $"Cơ sở dữ liệu (PostgreSQL {dbVersion}) chưa kết nối được nên không thể sao lưu trước khi cập nhật. Hãy bật HNMO đầy đủ rồi thử lại.");
        }

        return new UpdateReadinessCheck(
            freeBytes,
            requiredBytes,
            dbVersion,
            dbConfigured,
            dbUp,
            runningPlayers,
            Blocked: false,
            MessageKey: null,
            MessageEn: null,
            MessageVi: null);
    }
}
